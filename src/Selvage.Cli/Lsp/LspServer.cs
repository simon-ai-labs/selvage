using System.Threading.Channels;
using Selvage.Cli.Live;

namespace Selvage.Cli.Lsp;

/// <summary>What the editor shows about a project. Only <see cref="Judged"/> says anything about its rules.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LiveState>))]
public enum LiveState
{
    /// <summary>The text was changed, and the pause after typing is not over.</summary>
    Pending,
    Checking,

    /// <summary>Every rule has a verdict for exactly the text in the editor.</summary>
    Judged,
    Incomplete,
    Unavailable,
    Off,
    Untrusted,
    Paused,
}

/// <summary>
/// The language server of Selvage. It holds the text of the open documents, asks the service for a verdict when the user pauses, and shows it. Everything that was said about
/// an older text is taken back with the first change, so nothing on the screen is about another text than the one that is there.
/// </summary>
/// <param name="link">The way to the service.</param>
/// <param name="send">Sends a message to the editor. It must not block.</param>
/// <param name="pause">The pause after the last change (<see cref="Debounce"/>).</param>
/// <param name="trusted">The command line says that this workspace may run code. Otherwise the editor does.</param>
public sealed class LspServer(ILiveLink link, Action<JsonObject> send, Func<TimeSpan, CancellationToken, Task> pause, bool trusted)
{
    /// <summary>How long nothing may be typed before a verification begins.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(400);

    public const string Recheck = "selvage.recheck";
    public const string Pause = "selvage.pause";
    public const string Resume = "selvage.resume";
    public const string Status = "selvage.status";
    private const string ConfigFile = "selvage.config";

    private sealed record Document(string Uri, int? Version, string Text);

    private sealed class View
    {
        public LiveState State { get; set; } = LiveState.Pending;
        public string? Text { get; set; }
        public string? Request { get; set; }
        public int? Prepared { get; set; }
        public IReadOnlyList<LivePhase> Phases { get; set; } = [];
        public IReadOnlyList<LiveRule> Rules { get; set; } = [];
        public HashSet<string> Shown { get; } = new(LiveProject.Paths);
        public CancellationTokenSource? Waiting { get; set; }
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Document> _documents = new(LiveProject.Paths);
    private readonly SortedDictionary<string, View> _projects = new(LiveProject.Paths);

    /// <summary>The open files whose text is not known, because a change could not be read. Nothing is asked for their projects until the editor opens or closes them.</summary>
    private readonly HashSet<string> _unread = new(LiveProject.Paths);
    private ProjectFinder _finder = new([], false);

    /// <summary>What is known about the projects while one message is handled.</summary>
    private ProjectFinder.Look _projectsNow = new ProjectFinder([], false).Now();
    private bool _trusted = trusted;
    private bool _paused;
    private bool _refreshes;
    private bool _watches;
    private long _requests;
    private long _questions;

    /// <summary>What was scheduled and has not run yet. A test waits for it.</summary>
    public Task Scheduled { get; private set; } = Task.CompletedTask;

    private readonly TaskCompletionSource _fault = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Faults with the exception of work that nobody waits for and that failed in a way nobody foresaw. The language server ends with it, instead of showing "Checking" for good.</summary>
    public Task Fault => _fault.Task;

    private void Watch(Task work) => _ = work.ContinueWith(t => _fault.TrySetException(t.Exception!.InnerExceptions), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    /// <summary>How many files of built projects were read so far.</summary>
    public long ProjectsRead => _finder.Reads;

    /// <summary>The editor has asked for the shutdown, so the end that follows is a regular one.</summary>
    public bool Stopped { get; private set; }

    /// <summary>Handles one message.</summary>
    /// <returns>False after <c>exit</c>.</returns>
    public bool Handle(JsonObject message)
    {
        lock (_lock)
        {
            _projectsNow = _finder.Now();
            if (message["method"] is not JsonValue named || !named.TryGetValue(out string? method))
            {
                // The answer to a question of this server.
                return true;
            }

            if (method == "exit")
            {
                foreach (var view in _projects.Values)
                {
                    view.Waiting?.Cancel();
                }

                return false;
            }

            if (message["id"]?.DeepClone() is { } id)
            {
                var answer = Asked(method, message["params"]);
                answer["id"] = id;
                send(answer);
            }
            else
            {
                Told(method, message["params"]);
            }

            return true;
        }
    }

    private static JsonObject Result(JsonNode? result) => new() { ["result"] = result };

    private static JsonObject Refused(int code, string why) => new() { ["error"] = new JsonObject { ["code"] = code, ["message"] = why } };

    private static JsonObject Answer<T>(JsonNode? parameters, Func<T, JsonNode?> answer) where T : class
        => LspMessages.Read<T>(parameters) is var (about, problem) && about is not null ? Result(answer(about)) : Refused(-32602, problem!);

    /// <summary>The answer to a request, without its name.</summary>
    private JsonObject Asked(string method, JsonNode? parameters)
    {
        switch (method)
        {
            case "initialize":
                return Answer<LspMessages.Initialize>(parameters, Initialize);
            case "shutdown":
                Stopped = true;
                foreach (var project in _projects.Keys.ToList())
                {
                    Drop(project);
                }

                return Result(null);
            case "textDocument/codeLens":
                return Answer<LspMessages.About>(parameters, about => Lenses(LspText.PathOf(about.TextDocument.Uri)));
            case "workspace/executeCommand":
                return Answer<LspMessages.Execute>(parameters, execute => Command(execute.Command));
            default:
                return Refused(-32601, $"'{method}' is not supported.");
        }
    }

    private JsonObject Initialize(LspMessages.Initialize about)
    {
        var folders = about.WorkspaceFolders?.Select(f => f.Uri) ?? [about.RootUri ?? ""];
        _trusted |= about.InitializationOptions?.Trusted is { ValueKind: JsonValueKind.True };
        _finder = new ProjectFinder([.. folders.Select(LspText.PathOf).OfType<string>()], _trusted);
        _projectsNow = _finder.Now();
        _refreshes = about.Capabilities?.Workspace?.CodeLens?.RefreshSupport == true;
        _watches = about.Capabilities?.Workspace?.DidChangeWatchedFiles?.DynamicRegistration == true;
        return new JsonObject
        {
            ["capabilities"] = new JsonObject
            {
                ["positionEncoding"] = "utf-16",
                ["textDocumentSync"] = new JsonObject { ["openClose"] = true, ["change"] = 2 },
                ["codeLensProvider"] = new JsonObject { ["resolveProvider"] = false },
                ["executeCommandProvider"] = new JsonObject { ["commands"] = new JsonArray(Recheck, Pause, Resume, Status) },
            },
            ["serverInfo"] = new JsonObject { ["name"] = "Selvage", ["version"] = VerifyPipeline.ToolVersion },
        };
    }

    private void Told(string method, JsonNode? parameters)
    {
        switch (method)
        {
            case "initialized" when _watches:
                Ask("client/registerCapability", new JsonObject
                {
                    ["registrations"] = new JsonArray(new JsonObject
                    {
                        ["id"] = "selvage-files", ["method"] = "workspace/didChangeWatchedFiles",
                        ["registerOptions"] = new JsonObject
                        {
                            ["watchers"] = new JsonArray(new JsonObject { ["globPattern"] = "**/" + ConfigFile }, new JsonObject { ["globPattern"] = "**/obj/*.selvage.live.txt" }, new JsonObject { ["globPattern"] = "**/*.cs" }),
                        },
                    }),
                });
                break;
            case "textDocument/didOpen":
                Opened(LspMessages.Read<LspMessages.Open>(parameters).About?.TextDocument, parameters);
                break;
            case "textDocument/didChange":
                Edited(LspMessages.Read<LspMessages.Change>(parameters).About, parameters);
                break;
            case "textDocument/didClose":
                Closed(LspMessages.Read<LspMessages.About>(parameters).About?.TextDocument, parameters);
                break;
            case "workspace/didChangeWatchedFiles":
                if (LspMessages.Read<LspMessages.Watched>(parameters).About is { } watched)
                {
                    Watched([.. watched.Changes.Select(c => LspText.PathOf(c.Uri)).OfType<string>()]);
                }
                else
                {
                    // Something on the disk is another one now, and nobody knows what. No text of the editor is concerned.
                    AskAgain();
                }

                break;
        }
    }

    private void Opened(LspMessages.Opened? document, JsonNode? parameters)
    {
        if (document is null)
        {
            Unread(parameters);
        }
        else if (LspText.PathOf(document.Uri) is { } path)
        {
            _unread.Remove(path);
            _documents[path] = new Document(document.Uri, document.Version, document.Text);
            Changed(path);
        }
    }

    private void Edited(LspMessages.Change? change, JsonNode? parameters)
    {
        if (change is null)
        {
            Unread(parameters);
        }
        else if (LspText.PathOf(change.TextDocument.Uri) is { } path && !_unread.Contains(path) && _documents.TryGetValue(path, out var open))
        {
            _documents[path] = open with { Version = change.TextDocument.Version, Text = change.ContentChanges.Aggregate(open.Text, LspText.Apply) };
            Changed(path);
        }
    }

    private void Closed(LspMessages.Named? document, JsonNode? parameters)
    {
        if (document is null)
        {
            Unread(parameters);
        }
        else if (LspText.PathOf(document.Uri) is { } path && _unread.Remove(path) | _documents.Remove(path))
        {
            // From now on the file on the disk counts, which can have another text.
            Changed(path);
        }
    }

    /// <summary>A change of a text that cannot be read: what was said about the file may be about another text than the one on the screen. Without its name this holds for every open file.</summary>
    private void Unread(JsonNode? parameters)
    {
        List<string> files = LspMessages.UriIn(parameters) is not { } uri ? [.. _documents.Keys] : LspText.PathOf(uri) is { } path ? [path] : [];
        _unread.UnionWith(files.Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)));
        foreach (var project in files.SelectMany(_projectsNow.Of).Distinct(LiveProject.Paths).Where(_projects.ContainsKey).ToList())
        {
            Touch(project, Debounce);
        }
    }

    /// <summary>The open documents that a project compiles.</summary>
    private IEnumerable<KeyValuePair<string, Document>> DocumentsOf(string project) => _documents.Where(d => _projectsNow.Of(d.Key).Contains(project, LiveProject.Paths));

    private void AskAgain()
    {
        _finder.Forget();
        _projectsNow = _finder.Now();
        foreach (var path in _documents.Keys)
        {
            Changed(path);
        }
    }

    private void Watched(IReadOnlyList<string> files)
    {
        // An open document counts with its text in the editor, whatever happens to its file.
        var other = files.Where(f => !_documents.ContainsKey(f)).ToList();
        if (other.Exists(f => Path.GetFileName(f) == ConfigFile || !f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            AskAgain();
            return;
        }

        foreach (var project in other.SelectMany(_projectsNow.Of).Distinct(LiveProject.Paths).Where(_projects.ContainsKey).ToList())
        {
            Touch(project, Debounce);
        }
    }

    private void Changed(string path)
    {
        if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var project in _projectsNow.Of(path))
        {
            if (DocumentsOf(project).Any())
            {
                Touch(project, Debounce);
            }
            else
            {
                Drop(project);
            }
        }
    }

    /// <summary>Takes back what was said about the project and asks again after the pause.</summary>
    private void Touch(string project, TimeSpan after)
    {
        if (!_projects.TryGetValue(project, out var view))
        {
            _projects[project] = view = new View();
        }

        Withdraw(project, view);
        if (_paused)
        {
            Say(project, view, LiveState.Paused, "The verification of edits is paused.");
            return;
        }

        if (_unread.FirstOrDefault(f => _projectsNow.Of(f).Contains(project, LiveProject.Paths)) is { } unread)
        {
            End(project, view, LiveOutcome.Unavailable, Codes.LiveUnavailable, $"The editor sent a change of '{unread}' that cannot be read, so its text is not known. Close the file and open it again.");
            return;
        }

        Say(project, view, LiveState.Pending, null);
        var waiting = view.Waiting = new CancellationTokenSource();
        Watch(Scheduled = SubmitLaterAsync(project, view, waiting, after));
    }

    private async Task SubmitLaterAsync(string project, View view, CancellationTokenSource waiting, TimeSpan after)
    {
        try
        {
            await pause(after, waiting.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (waiting.IsCancellationRequested)
        {
            return;
        }

        lock (_lock)
        {
            _projectsNow = _finder.Now();

            // The next change can have come while this one waited for the lock.
            if (view.Waiting == waiting)
            {
                view.Waiting = null;
                Submit(project, view);
            }
        }
    }

    private void Submit(string project, View view)
    {
        if (LiveVerifier.Admit(project, _trusted) is { } refused)
        {
            End(project, view, refused.Outcome, refused.Code, refused.Text);
            return;
        }

        view.Request = (++_requests).ToString(CultureInfo.InvariantCulture);
        Say(project, view, LiveState.Checking, null);
        link.Send(new LiveRequest.Submit(view.Request, project, DocumentsOf(project).ToDictionary(d => d.Key, d => d.Value.Text), _trusted));
    }

    /// <summary>What the service says. Everything about another request than the newest of its project is dropped.</summary>
    public void Heard(LiveEvent said)
    {
        ArgumentNullException.ThrowIfNull(said);
        lock (_lock)
        {
            _projectsNow = _finder.Now();
            if (_projects.FirstOrDefault(p => p.Value.Request is { } newest && newest == said.Id) is not { Value: { } view, Key: var project })
            {
                return;
            }

            Action? show = said switch
            {
                LiveEvent.Verdict verdict => () => Judged(project, view, verdict),
                LiveEvent.Done done => () => Done(project, view, done),
                LiveEvent.Error error => () => Done(project, view, new LiveEvent.Done(error.Id, LiveOutcome.Unavailable, null, error.Text)),
                LiveEvent.Hello or LiveEvent.Progress or LiveEvent.Status or LiveEvent.Stopping => null,
            };
            show?.Invoke();
        }
    }

    private void Judged(string project, View view, LiveEvent.Verdict verdict)
    {
        (view.Rules, view.Phases) = (verdict.Rules, verdict.Phases);
        foreach (var file in verdict.Rules.SelectMany(r => r.Messages.Select(m => (Rule: r, Message: m))).GroupBy(m => m.Message.Place?.File ?? m.Rule.Declared.File, LiveProject.Paths))
        {
            Show(view, file.Key, [.. file.Select(m => Diagnostic(file.Key, m.Message, m.Message.Place ?? m.Rule.Declared))]);
        }

        Settle(project, view);
        Say(project, view, LiveState.Judged, null);
        RefreshLenses();
    }

    private void Done(string project, View view, LiveEvent.Done done)
    {
        view.Request = null;
        if (done.Outcome == LiveOutcome.Judged)
        {
            view.Prepared = done.Prepared;
            Say(project, view, LiveState.Judged, null);
        }
        else
        {
            End(project, view, done.Outcome, done.Code, done.Text);
        }
    }

    /// <summary>These requests get no answer any more. What the service had not said yet stays unknown.</summary>
    public void Lost(IReadOnlyCollection<string> requests, string why)
    {
        lock (_lock)
        {
            _projectsNow = _finder.Now();
            foreach (var (project, view) in _projects.Where(p => p.Value.Request is { } request && requests.Contains(request)).ToList())
            {
                view.Request = null;
                if (view.State == LiveState.Checking)
                {
                    End(project, view, LiveOutcome.Unavailable, Codes.LiveUnavailable, why);
                }
            }
        }
    }

    /// <summary>
    /// Says of the open files without a message that they have none. The marks were taken back with the change already, but an editor can lose what arrives together with its
    /// own change: Rider 2025.2 did, and a refutation stayed on text that was proven.
    /// </summary>
    private void Settle(string project, View view)
    {
        foreach (var file in DocumentsOf(project).Select(d => d.Key).Where(d => !view.Shown.Contains(d)).ToList())
        {
            Show(view, file, []);
        }
    }

    private void End(string project, View view, LiveOutcome outcome, string? code, string? text)
    {
        Settle(project, view);
        Say(project, view, outcome switch
        {
            LiveOutcome.Incomplete => LiveState.Incomplete,
            LiveOutcome.Off => LiveState.Off,
            LiveOutcome.Untrusted => LiveState.Untrusted,
            _ => LiveState.Unavailable,
        }, code is null ? text : $"{code}: {text}");
        if (code == Codes.BuildConfiguration && BuildPolicy.Nearest(Path.GetDirectoryName(project)!) is { } config)
        {
            Show(view, config, [Diagnostic(config, new RuleMessage(null, Codes.BuildConfiguration, text!), new SourcePlace(config, 1, 1, ""))]);
        }
    }

    /// <summary>Nobody has a document of the project open any more.</summary>
    private void Drop(string project)
    {
        if (_projects.Remove(project, out var view))
        {
            Withdraw(project, view);
        }
    }

    private void Withdraw(string project, View view)
    {
        view.Waiting?.Cancel();
        view.Waiting = null;
        if (view.Request is not null)
        {
            view.Request = null;
            link.Send(new LiveRequest.Cancel(project));
        }

        foreach (var file in view.Shown.ToList())
        {
            Show(view, file, []);
        }

        view.Prepared = null;
        if (view.Rules.Count > 0)
        {
            view.Rules = [];
            RefreshLenses();
        }
    }

    private JsonNode? Command(string? command)
    {
        switch (command)
        {
            case Recheck:
                _finder.Forget();
                _projectsNow = _finder.Now();
                foreach (var project in _documents.Keys.SelectMany(_projectsNow.Of).Distinct(LiveProject.Paths).ToList())
                {
                    Touch(project, TimeSpan.Zero);
                }

                break;
            case Pause or Resume:
                _paused = command == Pause;
                foreach (var project in _projects.Keys.ToList())
                {
                    Touch(project, TimeSpan.Zero);
                }

                break;
        }

        return new JsonArray([.. _projects.Select(p => Described(p.Key, p.Value))]);
    }

    private static JsonObject Described(string project, View view) => new()
    {
        ["project"] = project, ["state"] = view.State.ToString(), ["text"] = view.Text, ["rules"] = view.Rules.Count,
        ["proven"] = view.Rules.Count(r => r.Status == ResultStatus.Proven), ["prepared"] = view.Prepared,
        ["phases"] = new JsonArray([.. (view.State == LiveState.Judged ? view.Phases : []).Select(p => new JsonObject { ["name"] = p.Name, ["atMs"] = p.AtMs })]),
    };

    private void Say(string project, View view, LiveState state, string? text)
    {
        (view.State, view.Text) = (state, text);
        send(new JsonObject { ["method"] = "selvage/status", ["params"] = Described(project, view) });
    }

    /// <summary>Publishes the diagnostics of a file. Those of another project that compiles the same file stay beside them.</summary>
    private void Show(View view, string file, JsonArray diagnostics)
    {
        if (diagnostics.Count > 0)
        {
            view.Shown.Add(file);
        }
        else
        {
            view.Shown.Remove(file);
        }

        foreach (var other in _projects.Values.Where(v => v != view && v.Shown.Contains(file)))
        {
            foreach (var (rule, message) in other.Rules.SelectMany(r => r.Messages.Select(m => (r, m))).Where(m => LiveProject.Paths.Equals(m.m.Place?.File ?? m.r.Declared.File, file)))
            {
                diagnostics.Add(Diagnostic(file, message, message.Place ?? rule.Declared));
            }
        }

        _documents.TryGetValue(file, out var open);
        var about = new JsonObject { ["uri"] = open?.Uri ?? LspText.UriOf(file), ["diagnostics"] = diagnostics };
        if (open?.Version is { } version)
        {
            about["version"] = version;
        }

        send(new JsonObject { ["method"] = "textDocument/publishDiagnostics", ["params"] = about });
    }

    private JsonObject Diagnostic(string file, RuleMessage message, SourcePlace place) => new()
    {
        ["range"] = LspText.Range(_documents.TryGetValue(file, out var open) ? open.Text : null, place.Line, place.Column),
        ["severity"] = message.IsHint ? 3 : 1, ["code"] = message.Code, ["source"] = "Selvage", ["message"] = message.Text,
    };

    private JsonArray Lenses(string? path) => new([.. _projects.Values.SelectMany(v => v.Rules).Where(r => LiveProject.Paths.Equals(r.Declared.File, path))
        .GroupBy(r => (r.Declared.Line, r.Declared.Column)).Select(rules => new JsonObject
        {
            ["range"] = LspText.Range(null, rules.Key.Line, rules.Key.Column),
            ["command"] = new JsonObject { ["title"] = Title(rules.Select(r => r.Status)), ["command"] = Status },
        })]);

    /// <summary>Of a method that several projects compile the worst status is shown.</summary>
    private static string Title(IEnumerable<ResultStatus> statuses) => "Selvage: " + (statuses.Distinct().ToList() switch
    {
        var s when s.Contains(ResultStatus.Refuted) => "refuted for this text",
        var s when s.TrueForAll(one => one == ResultStatus.Proven) => "proven for this text, only a build confirms it",
        var s when s.Contains(ResultStatus.Unsupported) => "not supported",
        var s when s.Contains(ResultStatus.Unknown) => "open",
        _ => "not judged",
    });

    private void RefreshLenses()
    {
        if (_refreshes)
        {
            Ask("workspace/codeLens/refresh", null);
        }
    }

    private void Ask(string method, JsonObject? about)
        => send(new JsonObject { ["id"] = "selvage-" + (++_questions).ToString(CultureInfo.InvariantCulture), ["method"] = method, ["params"] = about });

    /// <summary>Serves one editor on two streams until it says goodbye or closes them.</summary>
    public static async Task<int> RunAsync(Stream input, Stream output, TextWriter errors, bool trusted, Func<CancellationToken, Task<(LiveClient? Client, string? Problem)>> connect, CancellationToken ct)
    {
        using var connection = new LspConnection(input, output);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);

        // Without a limit: no message may be dropped, because the editor shows what it heard last. An editor that does not read keeps them in memory until it ends.
        var outbox = Channel.CreateUnbounded<JsonObject>(new UnboundedChannelOptions { SingleReader = true });
        LspServer? server = null;
        var link = new LiveLink(connect, said => server!.Heard(said), (requests, why) => server!.Lost(requests, why));
        server = new LspServer(link, message => outbox.Writer.TryWrite(message), Task.Delay, trusted);
        var linking = link.RunAsync(stop.Token);
        var writing = WriteAsync();
        server.Watch(linking);
        server.Watch(writing);
        var ended = await Task.WhenAny(ReadAsync(), server.Fault).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        await ended.ConfigureAwait(false);
        await linking.ConfigureAwait(false);
        outbox.Writer.TryComplete();
        await writing.ConfigureAwait(false);
        return server.Stopped && connection.Problem is null ? ExitCodes.Fulfilled : ExitCodes.TechnicalError;

        async Task ReadAsync()
        {
            while (await connection.ReadAsync(ct).ConfigureAwait(false) is { } message && server.Handle(message))
            {
            }

            if (connection.Problem is { } problem)
            {
                await errors.WriteLineAsync($"Error: {Codes.LiveUnavailable}: The editor sent something that is no message of the Language Server Protocol. {problem}", CancellationToken.None).ConfigureAwait(false);
            }
        }

        async Task WriteAsync()
        {
            try
            {
                await foreach (var message in outbox.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
                {
                    await connection.WriteAsync(message, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (IOException)
            {
                // The editor has gone. Reading ends as well then.
            }
        }
    }
}
