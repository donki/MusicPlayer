using System.Reflection;
using DeviceRunners.VisualRunners;

namespace MusicPlayer.DeviceTests;

/// <summary>
/// Canal de resultados que, al acabar la tanda, deja en <c>resultados/</c> lo que recoge el PC:
/// <list type="bullet">
/// <item><c>hits.bin</c>: los contadores de coverlet (si el ensamblado va instrumentado), en el
///   formato de su fichero de aciertos (un entero con la cuenta y un entero por punto).</item>
/// <item><c>hits-path.txt</c>: la ruta del PC donde coverlet.console espera ese fichero.</item>
/// <item><c>fin.txt</c>: aprobadas, falladas y omitidas, y el nombre de las falladas. Es lo ultimo
///   que se escribe: el PC espera a que exista.</item>
/// </list>
/// </summary>
/// <remarks>
/// coverlet guarda los aciertos al salir el proceso (ProcessExit), que en Android no llega: el
/// sistema mata la app. Por eso se leen aqui los contadores, por reflexion, del rastreador que
/// coverlet inyecta en el ensamblado (Coverlet.Core.Instrumentation.Tracker.*).
/// </remarks>
public sealed class CoverageResultChannel(string folder) : IResultChannel
{
    private int _passed;
    private int _failed;
    private int _skipped;
    private readonly List<string> _failures = [];

    public bool IsOpen { get; private set; }

    public Task<bool> OpenChannel(string? message = null)
    {
        IsOpen = true;
        return Task.FromResult(true);
    }

    public void RecordResult(ITestResultInfo testResult)
    {
        lock (_failures)
        {
            switch (testResult.Status)
            {
                case TestResultStatus.Passed:
                    _passed++;
                    break;
                case TestResultStatus.Failed:
                    _failed++;
                    _failures.Add($"{testResult.TestCase.DisplayName}: {testResult.ErrorMessage}");
                    break;
                case TestResultStatus.Skipped:
                    _skipped++;
                    break;
            }
        }
    }

    public Task CloseChannel()
    {
        IsOpen = false;
        string summary;
        lock (_failures)
        {
            summary = $"aprobadas={_passed} falladas={_failed} omitidas={_skipped}\n" + string.Join("\n", _failures);
        }

        try
        {
            FlushCoverage(folder);
        }
        catch (Exception ex)
        {
            summary += $"\nCOBERTURA: {ex}";
        }

        File.WriteAllText(Path.Combine(folder, "fin.txt"), summary + "\n");
        return Task.CompletedTask;
    }

    internal static void FlushCoverage(string folder)
    {
        var tracker = typeof(CoverageResultChannel).Assembly.GetTypes()
            .FirstOrDefault(t => t.Namespace?.StartsWith("Coverlet.Core.Instrumentation.Tracker", StringComparison.Ordinal) == true);
        if (tracker is null)
            return; // sin instrumentar (compilacion normal)

        const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        var hits = (int[]?)tracker.GetField("HitsArray", Static)?.GetValue(null) ?? [];
        var path = (string?)tracker.GetField("HitsFilePath", Static)?.GetValue(null) ?? string.Empty;

        using (var writer = new BinaryWriter(File.Create(Path.Combine(folder, "hits.bin"))))
        {
            writer.Write(hits.Length);
            foreach (var hit in hits)
                writer.Write(hit);
        }

        File.WriteAllText(Path.Combine(folder, "hits-path.txt"), path);
    }
}
