using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Portal.Core.CashRegisters;
using Portal.Core.ChangeCounts;
using Portal.Core.Closing;
using Portal.Core.Logbook;

namespace Portal.Infrastructure.Closing;

/// <summary>An active cash register of the store of a run and whether it was counted today (decision 66): change money and money count are kept per register.</summary>
public sealed record ClosingRegisterState(Guid Id, string Name, bool ChangeCounted, bool MoneyCounted);

/// <summary>
/// A run with what the page needs: the frozen modules, the ticked points (with the time) and which embedded forms are done. The change money and the money
/// count are done when <b>every</b> active cash register of the store was counted today (<see cref="Registers"/>); a store without a register can finish neither.
/// </summary>
public sealed record ClosingRunState(
    ClosingRunRecord Run, IReadOnlyList<ClosingSnapshotModule> Modules, IReadOnlyDictionary<Guid, DateTimeOffset> Ticked, IReadOnlySet<string> EmbeddedDone,
    IReadOnlyList<ClosingRegisterState> Registers)
{
    public bool IsDone(ClosingSnapshotModule module) =>
        module.Kind == ClosingRules.EmbeddedKind
            ? module.EmbeddedKey is not null && EmbeddedDone.Contains(module.EmbeddedKey)
            : module.Items.All(i => Ticked.ContainsKey(i.Id));

    /// <summary>Everything except the signature is done: now the signature can be given.</summary>
    public bool ReadyToSign() => ClosingRules.ReadyToSign(Modules, Ticked.Keys.ToHashSet(), EmbeddedDone.Contains);

    /// <summary>What is still open before the run can be completed (empty = complete it).</summary>
    public IReadOnlyList<ClosingOpenPoint> Open() => ClosingRules.Open(Modules, Ticked.Keys.ToHashSet(), EmbeddedDone.Contains);
}

/// <summary>
/// The closing wizard (docs/ladenschluss.md): starts the run of a store for the local day with a frozen copy of its modules, ticks points, and completes the
/// run when everything is done. Embedded forms are done when their own data says so (the change money: counted today), so there is no second state.
/// </summary>
public sealed class ClosingService(PortalDbContext db, LogbookOptions options, TimeProvider time)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General);

    public DateOnly Today() => ChangeCountRules.DayOf(time.GetUtcNow(), options.Zone);

    /// <summary>The modules shown for a store, in order (empty: the store has none, no run can start).</summary>
    public async Task<List<ClosingModuleRecord>> ModulesOfAsync(Guid storeId, CancellationToken cancellationToken)
    {
        var ids = db.ClosingStoreModules.Where(s => s.StoreId == storeId).Select(s => s.ModuleId);
        var modules = await db.ClosingModules.AsNoTracking().Include(m => m.Items).Where(m => ids.Contains(m.Id)).OrderBy(m => m.Position).ThenBy(m => m.Id).ToListAsync(cancellationToken);
        return ClosingRules.SignatureLast(modules, m => m.EmbeddedKey); // the signature is always the last step
    }

    /// <summary>The run of the store for today, started with the modules of the store if there is none yet. <c>null</c> if the store has no modules.</summary>
    public async Task<ClosingRunRecord?> StartAsync(Guid storeId, Guid by, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var day = Today();
        var existing = await db.ClosingRuns.AsNoTracking().FirstOrDefaultAsync(r => r.StoreId == storeId && r.Day == day, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var modules = await ModulesOfAsync(storeId, cancellationToken);
        if (modules.Count == 0)
        {
            return null;
        }

        var snapshot = modules.Select(m => new ClosingSnapshotModule(
            m.Id, m.Name, m.Kind, m.EmbeddedKey, [.. m.Items.OrderBy(i => i.Position).ThenBy(i => i.Id).Select(i => new ClosingSnapshotItem(i.Id, i.Title, i.Hint))])).ToList();
        var run = new ClosingRunRecord { StoreId = storeId, Day = day, StartedAt = now, StartedBy = by, SnapshotJson = JsonSerializer.Serialize(snapshot, Json) };
        db.ClosingRuns.Add(run);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // somebody else started the run of this store at the same moment: take theirs
            db.Entry(run).State = EntityState.Detached;
            return await db.ClosingRuns.AsNoTracking().FirstAsync(r => r.StoreId == storeId && r.Day == day, cancellationToken);
        }

        await db.ClosingRuns.Where(r => r.Day < day.AddDays(-ClosingRules.RetentionDays)).ExecuteDeleteAsync(cancellationToken);
        return run;
    }

    public async Task<ClosingRunState?> StateAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await db.ClosingRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);
        return run is null ? null : await StateAsync(run, cancellationToken);
    }

    public async Task<ClosingRunState> StateAsync(ClosingRunRecord run, CancellationToken cancellationToken)
    {
        var modules = JsonSerializer.Deserialize<List<ClosingSnapshotModule>>(run.SnapshotJson, Json) ?? [];
        var ticked = await db.ClosingRunChecks.AsNoTracking().Where(c => c.RunId == run.Id).ToDictionaryAsync(c => c.ItemId, c => c.CheckedAt, cancellationToken);
        var done = new HashSet<string>(StringComparer.Ordinal);
        var registers = await db.CashRegisters.AsNoTracking()
            .Where(r => r.StoreId == run.StoreId && r.IsActive && r.Kind == CashRegisterKind.Register).OrderBy(r => r.Name).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken);
        var ids = registers.Select(r => r.Id).ToList();
        var changeCounted = (await db.ChangeCounts.AsNoTracking().Where(c => c.StoreId == run.StoreId && c.Day == run.Day && c.RegisterId != null && ids.Contains(c.RegisterId.Value))
            .Select(c => c.RegisterId!.Value).Distinct().ToListAsync(cancellationToken)).ToHashSet();
        var moneyCounted = (await db.MoneyCounts.AsNoTracking().Where(c => c.StoreId == run.StoreId && c.Day == run.Day && c.RegisterId != null && ids.Contains(c.RegisterId.Value))
            .Select(c => c.RegisterId!.Value).Distinct().ToListAsync(cancellationToken)).ToHashSet();
        var states = registers.Select(r => new ClosingRegisterState(r.Id, r.Name, changeCounted.Contains(r.Id), moneyCounted.Contains(r.Id))).ToList();
        if (states.Count > 0 && states.All(r => r.ChangeCounted))
        {
            done.Add(ClosingEmbeddedTypes.ChangeCount);
        }

        if (await db.LotteryStocks.AsNoTracking().AnyAsync(c => c.StoreId == run.StoreId && c.Day == run.Day, cancellationToken))
        {
            done.Add(ClosingEmbeddedTypes.LotteryStock);
        }

        if (states.Count > 0 && states.All(r => r.MoneyCounted))
        {
            done.Add(ClosingEmbeddedTypes.MoneyCount);
        }

        if (await db.ClosingRunSignatures.AsNoTracking().AnyAsync(s => s.RunId == run.Id, cancellationToken))
        {
            done.Add(ClosingEmbeddedTypes.Signature);
        }

        return new ClosingRunState(run, modules, ticked, done, states);
    }

    public enum SignResult { Ok, NoSuchRun, Completed, NoSignatureModule, NotReady }

    /// <summary>Stores the signature of the run (replacing an earlier one) once everything else is done.</summary>
    public async Task<SignResult> SignAsync(Guid runId, byte[] png, Guid by, CancellationToken cancellationToken)
    {
        var state = await StateAsync(runId, cancellationToken);
        if (state is null)
        {
            return SignResult.NoSuchRun;
        }

        if (state.Run.CompletedAt is not null)
        {
            return SignResult.Completed;
        }

        if (!state.Modules.Any(m => m.Kind == ClosingRules.EmbeddedKind && ClosingRules.IsSignature(m.EmbeddedKey)))
        {
            return SignResult.NoSignatureModule;
        }

        if (!state.ReadyToSign())
        {
            return SignResult.NotReady;
        }

        var existing = await db.ClosingRunSignatures.FirstOrDefaultAsync(s => s.RunId == runId, cancellationToken);
        if (existing is null)
        {
            db.ClosingRunSignatures.Add(new ClosingRunSignatureRecord { RunId = runId, SignedBy = by, SignedAt = time.GetUtcNow(), Png = png });
        }
        else
        {
            existing.SignedBy = by;
            existing.SignedAt = time.GetUtcNow();
            existing.Png = png;
        }

        await db.SaveChangesAsync(cancellationToken);
        return SignResult.Ok;
    }

    public enum TickResult { Ok, NoSuchRun, NoSuchItem, Completed }

    /// <summary>Ticks or unticks a point of the frozen modules of an open run.</summary>
    public async Task<TickResult> SetCheckedAsync(Guid runId, Guid itemId, bool isChecked, Guid by, CancellationToken cancellationToken)
    {
        var run = await db.ClosingRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);
        if (run is null)
        {
            return TickResult.NoSuchRun;
        }

        if (run.CompletedAt is not null)
        {
            return TickResult.Completed;
        }

        var modules = JsonSerializer.Deserialize<List<ClosingSnapshotModule>>(run.SnapshotJson, Json) ?? [];
        if (!modules.SelectMany(m => m.Items).Any(i => i.Id == itemId))
        {
            return TickResult.NoSuchItem;
        }

        var existing = await db.ClosingRunChecks.FirstOrDefaultAsync(c => c.RunId == runId && c.ItemId == itemId, cancellationToken);
        if (isChecked && existing is null)
        {
            db.ClosingRunChecks.Add(new ClosingRunCheckRecord { RunId = runId, ItemId = itemId, CheckedAt = time.GetUtcNow(), CheckedBy = by });
        }
        else if (!isChecked && existing is not null)
        {
            db.ClosingRunChecks.Remove(existing);
            // the signature confirms the finished steps: if one is open again, the signature has to be given again (it is the last step)
            await db.ClosingRunSignatures.Where(s => s.RunId == runId).ExecuteDeleteAsync(cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        return TickResult.Ok;
    }

    /// <summary>Completes the run if nothing is open; otherwise returns what is open and changes nothing. A completed run stays as it is.</summary>
    public async Task<(ClosingRunState State, IReadOnlyList<ClosingOpenPoint> Open)?> CompleteAsync(Guid runId, Guid by, CancellationToken cancellationToken)
    {
        var run = await db.ClosingRuns.FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);
        if (run is null)
        {
            return null;
        }

        var state = await StateAsync(run, cancellationToken);
        if (run.CompletedAt is not null)
        {
            return (state, []);
        }

        var open = state.Open();
        if (open.Count == 0)
        {
            run.CompletedAt = time.GetUtcNow();
            run.CompletedBy = by;
            await db.SaveChangesAsync(cancellationToken);
        }

        return (state, open);
    }
}
