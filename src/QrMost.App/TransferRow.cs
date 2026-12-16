using System.ComponentModel;
using QrMost.Core;

namespace QrMost.App;

public sealed class TransferRow(Transfer item) : INotifyPropertyChanged
{
    public Transfer Item { get; private set; } = item;
    public string Name => Item.Kind == TransferKind.Text ? "Текстовое сообщение" : Item.Name;
    public string Arrow => Item.Incoming ? "↓" : "↑";
    public string Date => Item.Time.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
    public double Percent => Item.Percent;
    public bool ShowInList => !Item.Incoming || Item.Status != TransferStatus.Waiting;
    public bool CanCancel => Item.IsActive && Item.Status != TransferStatus.Cancelling;
    public bool CanSave => Item.Incoming && Item.Status == TransferStatus.Completed && Item.SavedPath is not null;
    public bool CanOpenLink => Item.Kind == TransferKind.Link && Item.Status == TransferStatus.Completed;
    public bool CanReadText => Item.Kind == TransferKind.Text && Item.Status == TransferStatus.Completed;
    public bool ShowProgress => Item.Kind == TransferKind.File && Item.Status == TransferStatus.Sending;

    public string Details
    {
        get
        {
            string direction = Item.Incoming ? "Получение" : "Отправка";
            string amount = Item.Kind switch
            {
                TransferKind.Link => "ссылка",
                TransferKind.Text => $"{Item.Name.Length} симв.",
                _ => FormatSize(Item.Size)
            };
            string status = Item.Status switch
            {
                TransferStatus.Waiting => "ожидает подтверждения",
                TransferStatus.Sending when Item.Size > 0 => $"{Item.Percent:0}% · {FormatSize(Item.Bytes)} из {amount}",
                TransferStatus.Sending => "в процессе",
                TransferStatus.Cancelling => "отмена…",
                TransferStatus.Completed => "готово",
                TransferStatus.Declined => "отклонена",
                TransferStatus.Cancelled => "отменена",
                TransferStatus.Interrupted => "прервана",
                _ => Item.Error ?? "ошибка"
            };
            return $"{direction} · {amount} · {status}";
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Update(Transfer next)
    {
        Item = next;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.##} ГБ",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.##} МБ",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):0.##} КБ",
        _ => $"{bytes} Б"
    };
}

