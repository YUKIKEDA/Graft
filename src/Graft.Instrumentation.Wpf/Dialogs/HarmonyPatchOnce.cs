namespace Graft.Instrumentation.Wpf.Dialogs;

/// <summary>
/// Runs one-time Harmony patch initialization with rollback on failure.
/// </summary>
internal static class HarmonyPatchOnce
{
    /// <summary>
    /// Executes <paramref name="apply"/> once when <paramref name="applied"/> transitions from 0 to 1,
    /// invoking <paramref name="rollback"/> and resetting <paramref name="applied"/> to 0 if <paramref name="apply"/> throws.
    /// </summary>
    public static void Run(ref int applied, Action apply, Action rollback)
    {
        if (Interlocked.Exchange(ref applied, 1) != 0)
        {
            return;
        }

        try
        {
            apply();
        }
        catch
        {
            try
            {
                rollback();
            }
            catch
            {
                // Preserve the original patch failure if rollback also throws.
            }

            Interlocked.Exchange(ref applied, 0);
            throw;
        }
    }
}
