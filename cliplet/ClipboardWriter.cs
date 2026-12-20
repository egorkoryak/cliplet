using System.Threading.Tasks;

namespace Cliplet;

static class ClipboardWriter
{
    const int CannotOpenClipboard = unchecked((int)0x800401D0);

    // Retry only the failed stage. Repeating SetDataObject after a failed
    // Flush could overwrite a newer copy or generate duplicate notifications.
    internal static async Task RetryWhenClipboardBusy(Action operation, Func<bool> stillValid)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (!stillValid()) throw new OperationCanceledException();
                operation();
                return;
            }
            catch (COMException ex) when (ex.HResult == CannotOpenClipboard && attempt < 4)
            {
                await Task.Delay(20 << attempt);
            }
        }
    }

    static byte[]? lastWrite;

    internal static bool IsOwn(IDataObject data) =>
        lastWrite!=null && data.GetData(Content.Marker,false) is MemoryStream marker &&
        marker.Length==lastWrite.Length && marker.ToArray().AsSpan().SequenceEqual(lastWrite);

    public static async Task<uint> Publish(DataObject data, Func<bool> active)
    {
        uint initial = GetClipboardSequenceNumber();
        var token=Guid.NewGuid().ToByteArray();
        data.SetData(Content.Marker,new MemoryStream(token));
        await RetryWhenClipboardBusy(() => Clipboard.SetDataObject(data, false),
                    () => active() && GetClipboardSequenceNumber() == initial);
        lastWrite=token;
        // OLE can change the sequence while rendering delayed formats.
        // Confirm that the data still belongs to this operation before flushing.
        await RetryWhenClipboardBusy(Clipboard.Flush, () => Clipboard.IsCurrent(data));
        uint sequence=GetClipboardSequenceNumber();
        await RetryWhenClipboardBusy(() =>
        {
            var current=Clipboard.GetDataObject();
            if(current==null || !IsOwn(current) || sequence!=GetClipboardSequenceNumber())
                throw new OperationCanceledException();
        }, () => sequence==GetClipboardSequenceNumber());
        return sequence;
    }
}
