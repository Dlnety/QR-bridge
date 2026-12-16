namespace QrMost.Core;

public enum TransferKind { File, Link, Text }

public enum TransferStatus
{
    Waiting, Sending, Cancelling, Completed, Declined, Cancelled, Interrupted, Failed
}

public sealed record Transfer(
    Guid Id, TransferKind Kind, string Name, long Size, bool Incoming,
    DateTimeOffset Time, TransferStatus Status = TransferStatus.Waiting,
    long Bytes = 0, string? SavedPath = null, string? Error = null)
{
    public bool IsActive => Status is TransferStatus.Waiting or TransferStatus.Sending or TransferStatus.Cancelling;
    public double Percent => Status == TransferStatus.Completed ? 100 : Size > 0 ? Bytes * 100.0 / Size : 0;
}

public sealed class TransferEventArgs(Transfer transfer) : EventArgs
{
    public Transfer Transfer { get; } = transfer;
}

