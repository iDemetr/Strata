namespace CORE.Helpers;

internal static class SnapshotCommit
{
    internal static void Move(string temp, string path, bool overwrite, Action? validate = null,
        Action<int>? wait = null)
    {
        int[] delays = [10, 20, 40, 80, 160];
        for (int attempt = 0; ; attempt++)
        {
            validate?.Invoke();
            // Windows can deny replacement while a reader has the snapshot open.
            // Validation errors must propagate without a retry.
            try
            {
                File.Move(temp, path, overwrite);
                return;
            }
            catch (Exception ex) when (overwrite && OperatingSystem.IsWindows() && attempt < delays.Length &&
                (ex is IOException or UnauthorizedAccessException) &&
                ex.HResult is unchecked((int)0x80070005) or unchecked((int)0x80070020) or unchecked((int)0x80070021))
            {
                (wait ?? Thread.Sleep)(delays[attempt]);
            }
        }
    }
}
