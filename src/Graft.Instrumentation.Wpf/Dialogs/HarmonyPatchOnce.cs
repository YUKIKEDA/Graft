namespace Graft.Instrumentation.Wpf.Dialogs;

/// <summary>
/// Runs one-time Harmony patch initialization with rollback on failure.
/// </summary>
internal static class HarmonyPatchOnce
{
    /// <summary>
    /// Executes <paramref name="apply"/> once under <paramref name="gate"/> while <paramref name="applied"/> is <see langword="false"/>,
    /// invoking <paramref name="rollback"/> and leaving <paramref name="applied"/> <see langword="false"/> if <paramref name="apply"/> throws.
    /// </summary>
    public static void Run(object gate, ref bool applied, Action apply, Action rollback)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(rollback);

        lock (gate)
        {
            if (applied)
            {
                return;
            }

            try
            {
                apply();
                applied = true;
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

                applied = false;
                throw;
            }
        }
    }
}
