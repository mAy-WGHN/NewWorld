using System.Data.Common;
using System.Text;

namespace Shared.Infrastructure.Diagnostics;

/// <summary>
/// What may be logged about an exception: the types, the database error code and the stack traces. Never a message or the data
/// dictionary, because both can contain payload.
/// </summary>
public static class ExceptionDetails
{
    public static string Describe(Exception exception)
    {
        var text = new StringBuilder();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (text.Length > 0)
            {
                text.Append("\n caused by ");
            }

            text.Append(current.GetType().Name);
            if (current is DbException { SqlState: { } state })
            {
                text.Append(" (SqlState ").Append(state).Append(')');
            }

            if (current.StackTrace is { } stack)
            {
                text.Append('\n').Append(stack);
            }
        }

        return text.ToString();
    }
}
