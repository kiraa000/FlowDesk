namespace FlowDesk.Core.Palette;

/// <summary>Runs on a worker. A clipboard lock brackets sequence comparison and every mutation.</summary>
public static class ClipboardRestoreTransaction
{
    public static async Task<bool> RestoreAsync(uint expected, Func<uint> sequence, Func<bool> open,
        Action close, Func<bool> empty, IList<Func<bool>> formats, Action release,
        Action<string> report, Func<Task> delay, int attempts = 100)
    {
        bool emptied = false;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (sequence() != expected) { release(); return true; }
            if (open())
            {
                try
                {
                    if (sequence() != expected) { release(); return true; }
                    if (!emptied && !empty()) { report("Clipboard could not be emptied for restoration."); }
                    else
                    {
                        emptied = true;
                        for (int i = formats.Count - 1; i >= 0; i--)
                            if (formats[i]()) formats.RemoveAt(i);
                        expected = sequence();
                        if (formats.Count == 0) { release(); return true; }
                        report("Clipboard restore partially failed; retrying remaining formats.");
                    }
                }
                finally { close(); }
            }
            await delay().ConfigureAwait(false);
        }
        report("Clipboard restore failed; unrestored backup retained.");
        return false;
    }
}
