using Portal.Infrastructure.Files;
using Portal.Core.CashRegisters;

namespace Portal.Infrastructure.CashRegisters;

/// <summary>Photos as files in one folder (<c>Portal:CashRegisters:PhotoPath</c>, outside the application folder), named by id and extension.</summary>
public sealed class FileSystemCashRegisterPhotoStorage(string root) : FileFolder(root), ICashRegisterPhotoStorage;
