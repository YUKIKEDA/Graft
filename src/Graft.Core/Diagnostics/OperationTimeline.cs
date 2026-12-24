using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Graft.Core.Diagnostics;

/// <summary>
/// Collects post-operation PNG frames and finalizes an HTML timeline viewer.
/// </summary>
internal sealed class OperationTimeline
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private readonly TimelineOptions _options;
    private readonly Func<CancellationToken, Task<byte[]>> _capturePng;
    private readonly StepTracker? _stepTracker;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly List<TimelineFrame> _frames = [];
    private readonly List<string> _createdFiles = [];
    private bool _createdOutputDirectory;
    private bool _createdFramesDirectory;
    private bool _failed;
    private bool _finalized;
    private string? _indexPath;

    /// <summary>
    /// Initializes a new instance of the <see cref="OperationTimeline"/> class.
    /// </summary>
    /// <param name="options">Output and retention options.</param>
    /// <param name="capturePng">Captures PNG bytes of the current target window.</param>
    /// <param name="stepTracker">Optional step tracker used to group captured frames into logical steps.</param>
    public OperationTimeline(TimelineOptions options, Func<CancellationToken, Task<byte[]>> capturePng, StepTracker? stepTracker = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.OutputDirectory);
        ArgumentNullException.ThrowIfNull(capturePng);
        _options = options;
        _capturePng = capturePng;
        _stepTracker = stepTracker;
    }

    /// <summary>
    /// Gets the path to <c>index.html</c> after a successful finalize; otherwise null.
    /// </summary>
    public string? IndexPath
    {
        get
        {
            lock (_gate)
            {
                return _indexPath;
            }
        }
    }

    /// <summary>
    /// Marks that a Graft failure occurred (for <see cref="TimelineRetention.OnFailure"/>).
    /// </summary>
    public void MarkFailed()
    {
        lock (_gate)
        {
            _failed = true;
        }
    }

    /// <summary>
    /// Captures one frame after a successful operation (best-effort except when <paramref name="cancellationToken"/> is cancelled).
    /// </summary>
    /// <param name="action">FailureSteps / action id.</param>
    /// <param name="detail">Optional detail (automation id, etc.).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="pngBytes">
    /// Optional PNG to store as the frame. When omitted, <c>capturePng</c> (target window) is used.
    /// Pass the bytes from an element-clip screenshot so the frame matches the clip label.
    /// </param>
    /// <returns>A task that completes when the frame is stored or skipped.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task CaptureAfterAsync(string action, string? detail, CancellationToken cancellationToken = default, byte[]? pngBytes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        var maxFrames = ResolvedMaxFrames;
        lock (_gate)
        {
            if (_finalized || _frames.Count >= maxFrames)
            {
                return;
            }
        }

        var (stepId, stepPath, _) = _stepTracker?.GetCurrentContext() ?? (null, null, null);
        try
        {
            var png = pngBytes is { Length: > 0 } ? pngBytes : await _capturePng(cancellationToken).ConfigureAwait(false);
            if (png is null || png.Length == 0)
            {
                return;
            }

            var label = string.IsNullOrWhiteSpace(detail) ? action : $"{action}:{detail}";
            await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                int index;
                lock (_gate)
                {
                    if (_finalized || _frames.Count >= maxFrames)
                    {
                        return;
                    }

                    index = _frames.Count + 1;
                }

                if (!Directory.Exists(_options.OutputDirectory))
                {
                    Directory.CreateDirectory(_options.OutputDirectory);
                    _createdOutputDirectory = true;
                }

                if (!Directory.Exists(FramesDirectory))
                {
                    Directory.CreateDirectory(FramesDirectory);
                    _createdFramesDirectory = true;
                }

                var fileIndex = index;
                string fileName;
                string path;
                while (true)
                {
                    fileName = fileIndex.ToString("D4", CultureInfo.InvariantCulture) + ".png";
                    path = Path.Combine(FramesDirectory, fileName);
                    try
                    {
                        // Never overwrite or claim ownership of pre-existing frame files in a reused output directory.
                        await using var stream = new FileStream(
                            path,
                            FileMode.CreateNew,
                            FileAccess.Write,
                            FileShare.None,
                            bufferSize: 4096,
                            useAsync: true
                        );
                        try
                        {
                            await stream.WriteAsync(png, cancellationToken).ConfigureAwait(false);
                            break;
                        }
                        catch
                        {
                            stream.Close();
                            TryDeleteFile(path);
                            throw;
                        }
                    }
                    catch (IOException) when (File.Exists(path))
                    {
                        fileIndex++;
                    }
                }

                _stepTracker?.AttachFrame(stepId, index);
                lock (_gate)
                {
                    _createdFiles.Add(path);
                    _frames.Add(
                        new TimelineFrame
                        {
                            Index = index,
                            FileName = fileName,
                            Label = label,
                            Action = action,
                            Detail = detail,
                            StepId = stepId,
                            StepPath = stepPath,
                        }
                    );
                }
            }
            finally
            {
                _writeLock.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Timeline must not fail the driving operation.
        }
    }

    /// <summary>
    /// Writes HTML/JSON when retention allows; otherwise deletes only artifacts created by this instance.
    /// </summary>
    /// <returns>Path to <c>index.html</c>, or null when discarded / empty.</returns>
    public string? FinalizeArtifacts()
    {
        _writeLock.Wait();
        try
        {
            return FinalizeArtifactsCore();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>
    /// Awaits any in-flight frame write, then writes HTML/JSON or deletes only artifacts created by this instance.
    /// </summary>
    /// <returns>Path to <c>index.html</c>, or null when discarded / empty.</returns>
    public async Task<string?> FinalizeArtifactsAsync()
    {
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            return FinalizeArtifactsCore();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private string FramesDirectory => Path.Combine(_options.OutputDirectory, "frames");

    private int ResolvedMaxFrames => _options.MaxFrames > 0 ? _options.MaxFrames : TimelineOptions.DefaultMaxFrames;

    private string? FinalizeArtifactsCore()
    {
        bool keep;
        TimelineFrame[] snapshot;
        lock (_gate)
        {
            if (_finalized)
            {
                return _indexPath;
            }

            _finalized = true;
            keep = _options.Retention == TimelineRetention.Always || (_options.Retention == TimelineRetention.OnFailure && _failed);
            snapshot = _frames.ToArray();
        }

        if (!keep || snapshot.Length == 0)
        {
            TryDeleteOutput();
            lock (_gate)
            {
                _indexPath = null;
            }

            return null;
        }

        if (!Directory.Exists(_options.OutputDirectory))
        {
            Directory.CreateDirectory(_options.OutputDirectory);
            _createdOutputDirectory = true;
        }

        var manifestPath = Path.Combine(_options.OutputDirectory, "timeline.json");
        var indexPath = Path.Combine(_options.OutputDirectory, "index.html");
        var delay = _options.FrameDelayMilliseconds;
        if (delay <= 0)
        {
            delay = TimelineOptions.DefaultFrameDelayMilliseconds;
        }

        var steps = _stepTracker?.Snapshot() ?? [];
        var manifest = new TimelineManifest
        {
            FrameDelayMilliseconds = delay,
            Frames = snapshot,
            Steps = steps.Length == 0 ? null : steps,
        };

        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, JsonOptions), Encoding.UTF8);
        File.WriteAllText(indexPath, TimelineHtml.Build(manifest), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        lock (_gate)
        {
            _createdFiles.Add(manifestPath);
            _createdFiles.Add(indexPath);
            _indexPath = indexPath;
            return _indexPath;
        }
    }

    private void TryDeleteOutput()
    {
        List<string> files;
        bool createdFrames;
        bool createdOutput;
        lock (_gate)
        {
            files = new List<string>(_createdFiles);
            _createdFiles.Clear();
            createdFrames = _createdFramesDirectory;
            createdOutput = _createdOutputDirectory;
        }

        foreach (var file in files)
        {
            TryDeleteFile(file);
        }

        if (createdFrames)
        {
            TryDeleteEmptyDirectory(FramesDirectory);
        }

        if (createdOutput)
        {
            TryDeleteEmptyDirectory(_options.OutputDirectory);
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort discard.
        }
    }

    private static void TryDeleteEmptyDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path, recursive: false);
            }
        }
        catch
        {
            // Best-effort discard.
        }
    }

    private sealed class TimelineFrame
    {
        public int Index { get; init; }

        public string FileName { get; init; } = string.Empty;

        public string Label { get; init; } = string.Empty;

        public string Action { get; init; } = string.Empty;

        public string? Detail { get; init; }

        public int? StepId { get; init; }

        public IReadOnlyList<string>? StepPath { get; init; }
    }

    private sealed class TimelineManifest
    {
        public int FrameDelayMilliseconds { get; init; }

        public TimelineFrame[] Frames { get; init; } = [];

        public StepTracker.TimelineStepSnapshot[]? Steps { get; init; }
    }

    private static class TimelineHtml
    {
        public static string Build(TimelineManifest manifest)
        {
            var framesJson = JsonSerializer.Serialize(manifest.Frames, JsonOptions);
            var stepsJson = JsonSerializer.Serialize(manifest.Steps ?? [], JsonOptions);
            var delay = manifest.FrameDelayMilliseconds.ToString(CultureInfo.InvariantCulture);
            return $$"""
                <!DOCTYPE html>
                <html lang="en">
                <head>
                  <meta charset="utf-8" />
                  <title>Graft operation timeline</title>
                  <style>
                    body { font-family: Segoe UI, sans-serif; margin: 16px; background: #111; color: #eee; }
                    .layout { display: flex; gap: 16px; align-items: flex-start; flex-wrap: wrap; }
                    .sidebar { min-width: 260px; max-width: 340px; flex: 0 0 auto; }
                    .viewer { flex: 1 1 520px; }
                    img { max-width: 100%; border: 1px solid #444; background: #222; }
                    .label { font-size: 18px; margin: 8px 0; min-height: 1.4em; }
                    .meta { color: #aaa; margin-bottom: 12px; }
                    .controls button, .controls select { margin-right: 8px; padding: 6px 10px; }
                    details.step-group { border: 1px solid #333; border-radius: 4px; margin-bottom: 6px; padding: 4px 8px; background: #181818; }
                    details.step-group summary { cursor: pointer; font-weight: 600; padding: 2px 0; }
                    .step-description { color: #aaa; font-size: 12px; margin: 2px 0 4px 12px; white-space: pre-wrap; }
                    .step-passed { color: #6ee7b7; }
                    .step-failed { color: #fca5a5; }
                    .step-running { color: #fcd34d; }
                    .step-frames button { display: block; width: 100%; text-align: left; margin: 2px 0; padding: 3px 6px; background: #222; color: #ddd; border: 1px solid #333; cursor: pointer; }
                    .step-frames button.active { border-color: #60a5fa; background: #1e3a5f; }
                  </style>
                </head>
                <body>
                  <h1>Graft operation timeline</h1>
                  <div class="layout">
                    <aside class="sidebar" id="steps"></aside>
                    <main class="viewer">
                      <div class="meta" id="meta"></div>
                      <div class="label" id="label"></div>
                      <div class="controls">
                        <button type="button" id="prev">Prev</button>
                        <button type="button" id="play">Play</button>
                        <button type="button" id="next">Next</button>
                        <label>Speed
                          <select id="speed">
                            <option value="0.5">0.5x</option>
                            <option value="1" selected>1x</option>
                            <option value="2">2x</option>
                          </select>
                        </label>
                      </div>
                      <p><img id="frame" alt="timeline frame" /></p>
                    </main>
                  </div>
                  <script>
                    const frames = {{framesJson}};
                    const steps = {{stepsJson}};
                    const baseDelay = {{delay}};
                    let i = 0;
                    let timer = null;
                    const img = document.getElementById('frame');
                    const label = document.getElementById('label');
                    const meta = document.getElementById('meta');
                    const speedEl = document.getElementById('speed');
                    const stepsEl = document.getElementById('steps');

                    function renderSteps() {
                      if (!steps.length) { stepsEl.style.display = 'none'; return; }
                      const byParent = new Map();
                      for (const s of steps) {
                        const key = s.parentId ?? 0;
                        if (!byParent.has(key)) byParent.set(key, []);
                        byParent.get(key).push(s);
                      }
                      function appendChildren(container, parentId) {
                        for (const s of byParent.get(parentId) || []) {
                          const det = document.createElement('details');
                          det.className = 'step-group';
                          det.open = true;
                          const sum = document.createElement('summary');
                          sum.className = 'step-' + (s.status || 'passed');
                          const ms = typeof s.durationMs === 'number' ? ' (' + s.durationMs + 'ms)' : '';
                          sum.textContent = s.name + ' [' + (s.status || 'passed') + ']' + ms;
                          det.appendChild(sum);
                          if (s.description) {
                            const desc = document.createElement('div');
                            desc.className = 'step-description';
                            desc.textContent = s.description;
                            det.appendChild(desc);
                          }
                          const list = document.createElement('div');
                          list.className = 'step-frames';
                          frames.forEach((f, idx) => {
                            if (f.stepId === s.id) {
                              const btn = document.createElement('button');
                              btn.type = 'button';
                              btn.dataset.frameIndex = String(idx);
                              btn.textContent = '#' + f.index + ' ' + f.label;
                              btn.onclick = () => { stop(); show(idx); };
                              list.appendChild(btn);
                            }
                          });
                          det.appendChild(list);
                          appendChildren(det, s.id);
                          container.appendChild(det);
                        }
                      }
                      appendChildren(stepsEl, 0);
                    }

                    function show(idx) {
                      if (!frames.length) return;
                      i = (idx + frames.length) % frames.length;
                      const f = frames[i];
                      img.src = 'frames/' + f.fileName;
                      const crumb = Array.isArray(f.stepPath) && f.stepPath.length ? '[' + f.stepPath.join(' > ') + '] ' : '';
                      label.textContent = crumb + f.label;
                      meta.textContent = 'Frame ' + (i + 1) + ' / ' + frames.length;
                      stepsEl.querySelectorAll('button[data-frame-index]').forEach(btn => {
                        btn.classList.toggle('active', Number(btn.dataset.frameIndex) === i);
                      });
                    }

                    function stop() {
                      if (timer) { clearTimeout(timer); timer = null; }
                      document.getElementById('play').textContent = 'Play';
                    }

                    function schedule() {
                      stop();
                      document.getElementById('play').textContent = 'Pause';
                      const factor = parseFloat(speedEl.value) || 1;
                      timer = setTimeout(() => {
                        show(i + 1);
                        schedule();
                      }, Math.max(50, baseDelay / factor));
                    }

                    document.getElementById('prev').onclick = () => { stop(); show(i - 1); };
                    document.getElementById('next').onclick = () => { stop(); show(i + 1); };
                    document.getElementById('play').onclick = () => {
                      if (timer) { stop(); } else { schedule(); }
                    };
                    speedEl.onchange = () => { if (timer) schedule(); };
                    renderSteps();
                    show(0);
                    if (frames.length) schedule();
                  </script>
                </body>
                </html>
                """;
        }
    }
}
