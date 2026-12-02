using System.Collections.ObjectModel;
using System.IO;
using TJRitzs.UnreleasedCollectionManager.Core;
using TJRitzs.UnreleasedCollectionManager.Services;

namespace TJRitzs.UnreleasedCollectionManager;

public sealed class SongRow : ObservableObject
{
    private readonly MainViewModel _vm;
    public ChecklistSong Song { get; }
    public SongRow(MainViewModel vm, ChecklistSong song) { _vm = vm; Song = song; }

    public string Title => SongMatcher.DisplayTitle(Song);
    public string Era => Song.Era;
    public int Year => Song.Year;
    public string Portion => Song.Portion;
    public string TargetQuality => Song.Quality;
    public string GrailMark => Song.Grail ? "★" : "";
    public string CurrentLabel => _vm.Store.PeekState(Song)?.MatchedQualityLabel ?? "—";
    public SongState State => GrabQueue.ComputeState(Song, _vm.Store.PeekState(Song));
    public string StateLabel => State switch
    {
        SongState.Have => "Have",
        SongState.UpgradeAvailable => "Upgrade available",
        SongState.Missing => "Missing",
        SongState.NeedsEars => "Needs ears",
        SongState.Skipped => "Skipped",
        _ => ""
    };
    public string LinkLabel
    {
        get
        {
            var st = _vm.Store.PeekState(Song);
            if (st is null || Song.Links.Count == 0) return "Not checked";
            var statuses = Song.Links.Select(l => st.LinkStatuses.TryGetValue(l, out var s) ? s : LinkStatus.Unknown).ToList();
            if (statuses.Any(s => s == LinkStatus.Alive)) return "Alive";
            if (statuses.All(s => s == LinkStatus.Dead)) return "Dead link";
            if (statuses.Any(s => s == LinkStatus.Blocked)) return "Blocked — check in browser";
            if (statuses.Any(s => s == LinkStatus.Error)) return "Check failed";
            return "Not checked";
        }
    }
    public string ExplicitText
    {
        get => _vm.Checklist.ResolveExplicit(Song, _vm.Store.PeekState(Song)).ToString();
        set
        {
            if (!Enum.TryParse<ExplicitStatus>(value, out var parsed)) return;
            var st = _vm.Store.StateFor(Song);
            st.ExplicitOverride = parsed;
            st.ExplicitSetByUser = true;
            _vm.Store.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ExplicitFlag));
            _vm.OnExplicitChanged(Song);
        }
    }
    public string ExplicitFlag =>
        _vm.Checklist.ResolveExplicit(Song, _vm.Store.PeekState(Song)) == ExplicitStatus.Unknown
            ? "needs ears"
            : _vm.Store.PeekState(Song) is { ExplicitSetByUser: true } ? "set by you" : "from tracker notes";
    public void Refresh()
    {
        OnPropertyChanged(nameof(CurrentLabel));
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(StateLabel));
        OnPropertyChanged(nameof(LinkLabel));
        OnPropertyChanged(nameof(ExplicitText));
        OnPropertyChanged(nameof(ExplicitFlag));
    }
}

public sealed class QueueRow : ObservableObject
{
    public QueueEntry Entry { get; }
    public SongRow Row { get; }
    public QueueRow(QueueEntry entry, SongRow row) { Entry = entry; Row = row; }
    public string Title => Row.Title;
    public string EraYear => $"{Entry.Song.Era} · {Entry.Song.Year}";
    public string Portion => Entry.Song.Portion;
    public string Target => Entry.Song.Quality;
    public string Current => Entry.CurrentLabel ?? "—";
    public string Kind => Entry.State == SongState.Missing ? "Missing" : "Upgrade";
    public string GrailMark => Entry.Song.Grail ? "★" : "";
    public string LinkLabel => Row.LinkLabel;
    public void Refresh() => OnPropertyChanged(nameof(LinkLabel));
}

public sealed class EraProgress : ObservableObject
{
    public string Era { get; set; } = "";
    public string Folder { get; set; } = "";
    public int Have { get; set; }
    public int Total { get; set; }
    public double Percent => Total == 0 ? 0 : 100.0 * Have / Total;
    public string Label => $"{Have} / {Total}";
}

public sealed class UnmatchedRow : ObservableObject
{
    public UnmatchedFile Item { get; }
    public UnmatchedRow(UnmatchedFile item) => Item = item;
    public string FileName => Item.File.FileName;
    public string PathText => Item.File.Path;
    public string Detail => $"{Item.File.QualityLabel} · {Item.File.DurationSeconds:0}s";
    public string Note => Item.Note ?? "";
    public string Suggestion => Item.Suggestion ?? "";
    private string _assignTitle = "";
    public string AssignTitle { get => _assignTitle; set => Set(ref _assignTitle, value); }
}

public sealed class MainViewModel : ObservableObject
{
    public StateStore Store { get; } = new();
    public Checklist Checklist { get; private set; } = null!;
    private DownloadsWatcher? _watcher;
    private readonly Dictionary<string, SongRow> _rowsById = new();

    public ObservableCollection<SongRow> Songs { get; } = new();
    public ObservableCollection<QueueRow> Queue { get; } = new();
    public ObservableCollection<QueueRow> Skipped { get; } = new();
    public ObservableCollection<UnmatchedRow> Unmatched { get; } = new();
    public ObservableCollection<ActivityEntry> Activity { get; } = new();
    public ObservableCollection<EraProgress> Eras { get; } = new();
    public ObservableCollection<string> AllTitles { get; } = new();
    public string[] ExplicitOptions { get; } = { "Unknown", "Explicit", "Clean", "Instrumental" };
    public string[] LibraryFilters { get; } = { "All", "Have", "Upgrade available", "Missing", "Needs ears", "Unknown explicit", "Grails" };

    private string _status = "Ready.";
    public string Status { get => _status; set => Set(ref _status, value); }
    private bool _isBusy;
    public bool IsBusy { get => _isBusy; set { if (Set(ref _isBusy, value)) RaiseCommands(); } }
    private string _search = "";
    public string Search { get => _search; set { if (Set(ref _search, value)) ApplyFilter(); } }
    private string _filter = "All";
    public string Filter { get => _filter; set { if (Set(ref _filter, value)) ApplyFilter(); } }
    private string _currentPage = "Dashboard";
    public string CurrentPage { get => _currentPage; set { if (Set(ref _currentPage, value)) { OnPropertyChanged(nameof(PageDashboard)); OnPropertyChanged(nameof(PageLibrary)); OnPropertyChanged(nameof(PageQueue)); OnPropertyChanged(nameof(PageActivity)); OnPropertyChanged(nameof(PageSettings)); } } }
    public bool PageDashboard => CurrentPage == "Dashboard";
    public bool PageLibrary => CurrentPage == "Library";
    public bool PageQueue => CurrentPage == "Queue";
    public bool PageActivity => CurrentPage == "Activity";
    public bool PageSettings => CurrentPage == "Settings";

    public int TotalCount => Checklist.Songs.Count;
    public int HaveCount => Checklist.Songs.Count(s => GrabQueue.ComputeState(s, Store.PeekState(s)) == SongState.Have);
    public int UpgradeCount => Checklist.Songs.Count(s => GrabQueue.ComputeState(s, Store.PeekState(s)) == SongState.UpgradeAvailable);
    public int MissingCount => Checklist.Songs.Count(s => GrabQueue.ComputeState(s, Store.PeekState(s)) == SongState.Missing);
    public int GrailsSecured => Checklist.Songs.Count(s => s.Grail && Store.PeekState(s)?.MatchedFilePath is not null);
    public int GrailsTotal => Checklist.Songs.Count(s => s.Grail);
    public double ProgressPercent => TotalCount == 0 ? 0 : 100.0 * (HaveCount + UpgradeCount) / TotalCount;
    public string ProgressLabel => $"{HaveCount + UpgradeCount} / {TotalCount} songs in hand";

    public string SettingsLibraryFolders
    {
        get => string.Join(Environment.NewLine, Store.Settings.LibraryFolders);
        set { Store.Settings.LibraryFolders = value.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList(); OnPropertyChanged(); }
    }
    public string SettingsDownloads { get => Store.Settings.DownloadsFolder; set { Store.Settings.DownloadsFolder = value; OnPropertyChanged(); } }
    public string SettingsCollection { get => Store.Settings.CollectionRoot; set { Store.Settings.CollectionRoot = value; OnPropertyChanged(); } }
    public string SettingsFpcalc { get => Store.Settings.FpcalcPathOverride; set { Store.Settings.FpcalcPathOverride = value; OnPropertyChanged(); } }
    public string SettingsChecklist { get => Store.Settings.ChecklistPathOverride; set { Store.Settings.ChecklistPathOverride = value; OnPropertyChanged(); } }
    public bool SettingsWatch { get => Store.Settings.WatchDownloads; set { Store.Settings.WatchDownloads = value; OnPropertyChanged(); } }

    public AsyncRelayCommand ScanCommand { get; }
    public AsyncRelayCommand ResyncCommand { get; }
    public AsyncRelayCommand ApplyTagsCommand { get; }
    public AsyncRelayCommand CheckLinksCommand { get; }
    public AsyncRelayCommand ProcessDownloadsCommand { get; }
    public RelayCommand OpenLinkCommand { get; }
    public RelayCommand OpenNextFiveCommand { get; }
    public RelayCommand SkipCommand { get; }
    public RelayCommand UnskipCommand { get; }
    public AsyncRelayCommand MarkGrabbedCommand { get; }
    public AsyncRelayCommand FileUnmatchedCommand { get; }
    public RelayCommand SaveSettingsCommand { get; }
    public RelayCommand NavCommand { get; }
    public RelayCommand OpenCollectionCommand { get; }

    public MainViewModel()
    {
        Store.Load();
        LoadChecklist();
        foreach (var a in Store.Activity.TakeLast(200).Reverse()) Activity.Add(a);
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        ResyncCommand = new AsyncRelayCommand(ResyncAsync, () => !IsBusy);
        ApplyTagsCommand = new AsyncRelayCommand(ApplyTagsAsync, () => !IsBusy);
        CheckLinksCommand = new AsyncRelayCommand(CheckLinksAsync, () => !IsBusy);
        ProcessDownloadsCommand = new AsyncRelayCommand(ProcessDownloadsAsync, () => !IsBusy);
        OpenLinkCommand = new RelayCommand(p => OpenLink(p as QueueRow));
        OpenNextFiveCommand = new RelayCommand(OpenNextFive);
        SkipCommand = new RelayCommand(p => SetSkipped(p as QueueRow, true));
        UnskipCommand = new RelayCommand(p => SetSkipped(p as QueueRow, false));
        MarkGrabbedCommand = new AsyncRelayCommand(p => MarkGrabbedAsync(p as QueueRow));
        FileUnmatchedCommand = new AsyncRelayCommand(p => FileUnmatchedAsync(p as UnmatchedRow));
        SaveSettingsCommand = new RelayCommand(SaveSettings);
        NavCommand = new RelayCommand(p => CurrentPage = p?.ToString() ?? "Dashboard");
        OpenCollectionCommand = new RelayCommand(() =>
        {
            if (Directory.Exists(Store.Settings.CollectionRoot)) BrowserOpener.OpenFolder(Store.Settings.CollectionRoot);
        });
        RefreshAll();
        StartWatcher();
        Log("info", "TJ's Unreleased Collection Manager ready. Point it at your folders in Settings, then Scan.");
    }

    private void LoadChecklist()
    {
        try
        {
            Checklist = !string.IsNullOrWhiteSpace(Store.Settings.ChecklistPathOverride) && File.Exists(Store.Settings.ChecklistPathOverride)
                ? Checklist.LoadFromFile(Store.Settings.ChecklistPathOverride)
                : Checklist.LoadEmbedded();
        }
        catch (Exception ex)
        {
            Checklist = Checklist.LoadEmbedded();
            Log("warn", $"Checklist resync file failed ({ex.Message}); using the bundled checklist.");
        }
        _rowsById.Clear();
        foreach (var s in Checklist.Songs) _rowsById[s.Id] = new SongRow(this, s);
        AllTitles.Clear();
        foreach (var t in Checklist.Songs.Select(SongMatcher.DisplayTitle).OrderBy(x => x)) AllTitles.Add(t);
    }

    private ScanContext Ctx() => new()
    {
        Checklist = Checklist,
        Store = Store,
        Log = Log,
        Progress = msg => Status = msg
    };

    public void Log(string kind, string message)
    {
        var entry = new ActivityEntry { Kind = kind, Message = message };
        Store.Activity.Add(entry);
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            Activity.Insert(0, entry);
            while (Activity.Count > 300) Activity.RemoveAt(Activity.Count - 1);
        });
        Status = message;
    }

    public void OnExplicitChanged(ChecklistSong song)
    {
        Log("info", $"{SongMatcher.DisplayTitle(song)}: explicit status set to {Checklist.ResolveExplicit(song, Store.PeekState(song))}. Use Apply Tags to rewrite filed copies.");
        RefreshStats();
    }

    private void RefreshAll()
    {
        ApplyFilter();
        RefreshQueue();
        RefreshStats();
    }

    private void ApplyFilter()
    {
        Songs.Clear();
        foreach (var row in _rowsById.Values
                     .Where(r => Filter switch
                     {
                         "Have" => r.State == SongState.Have,
                         "Upgrade available" => r.State == SongState.UpgradeAvailable,
                         "Missing" => r.State == SongState.Missing,
                         "Needs ears" => r.State == SongState.NeedsEars,
                         "Unknown explicit" => Checklist.ResolveExplicit(r.Song, Store.PeekState(r.Song)) == ExplicitStatus.Unknown,
                         "Grails" => r.Song.Grail,
                         _ => true
                     })
                     .Where(r => Search.Length == 0 || r.Title.Contains(Search, StringComparison.OrdinalIgnoreCase) || r.Era.Contains(Search, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(r => r.Song.Year).ThenBy(r => r.Song.Era).ThenBy(r => r.Song.TrackNumber))
            Songs.Add(row);
    }

    private void RefreshQueue()
    {
        Queue.Clear();
        Skipped.Clear();
        foreach (var entry in GrabQueue.Build(Checklist, s => Store.PeekState(s)))
            Queue.Add(new QueueRow(entry, _rowsById[entry.Song.Id]));
        foreach (var song in Checklist.Songs.Where(s => Store.PeekState(s) is { Skipped: true }))
        {
            var target = QualityScoring.ChecklistScore(song.Quality);
            Skipped.Add(new QueueRow(new QueueEntry { Song = song, State = SongState.Skipped, TargetScore = target }, _rowsById[song.Id]));
        }
    }

    private void RefreshStats()
    {
        foreach (var r in _rowsById.Values) r.Refresh();
        Eras.Clear();
        foreach (var g in Checklist.Songs.GroupBy(s => s.Era).OrderBy(g => g.Min(s => s.SortDate?.Year ?? s.Year)))
        {
            Eras.Add(new EraProgress
            {
                Era = g.Key,
                Folder = g.First().EraFolderName,
                Total = g.Count(),
                Have = g.Count(s => Store.PeekState(s)?.MatchedFilePath is not null)
            });
        }
        OnPropertyChanged(nameof(HaveCount));
        OnPropertyChanged(nameof(UpgradeCount));
        OnPropertyChanged(nameof(MissingCount));
        OnPropertyChanged(nameof(GrailsSecured));
        OnPropertyChanged(nameof(GrailsTotal));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(ProgressLabel));
        OnPropertyChanged(nameof(TotalCount));
    }

    private void RaiseCommands()
    {
        ScanCommand.Raise(); ResyncCommand.Raise(); ApplyTagsCommand.Raise();
        CheckLinksCommand.Raise(); ProcessDownloadsCommand.Raise();
    }

    private async Task ScanAsync()
    {
        IsBusy = true;
        try
        {
            var report = await LibraryScanner.ScanAsync(Ctx());
            Unmatched.Clear();
            foreach (var u in report.Unmatched) Unmatched.Add(new UnmatchedRow(u));
            RefreshAll();
        }
        catch (Exception ex) { Log("warn", $"Scan failed: {ex.Message}"); }
        finally { IsBusy = false; Status = "Ready."; }
    }

    private async Task ResyncAsync()
    {
        IsBusy = true;
        try
        {
            await Task.Run(() => LoadChecklist());
            RefreshAll();
            Log("info", $"Checklist resynced: {Checklist.Songs.Count} collectible songs.");
        }
        catch (Exception ex) { Log("warn", $"Resync failed: {ex.Message}"); }
        finally { IsBusy = false; }
    }

    private async Task ApplyTagsAsync()
    {
        IsBusy = true;
        try
        {
            var n = await Task.Run(() => CollectionFiler.ApplyTagsToCollection(Ctx()));
            RefreshAll();
            Log("info", $"Tags applied to {n} filed songs.");
        }
        catch (Exception ex) { Log("warn", $"Apply tags failed: {ex.Message}"); }
        finally { IsBusy = false; }
    }

    private async Task CheckLinksAsync()
    {
        IsBusy = true;
        try
        {
            var songs = Checklist.Songs.Where(s => s.Links.Count > 0).ToList();
            var done = 0;
            using var sem = new SemaphoreSlim(4);
            var tasks = songs.Select(async song =>
            {
                await sem.WaitAsync();
                try
                {
                    var state = Store.StateFor(song);
                    foreach (var link in song.Links)
                        state.LinkStatuses[link] = await LinkChecker.CheckAsync(link);
                    var n = Interlocked.Increment(ref done);
                    Status = $"Checking links {n}/{songs.Count}…";
                }
                finally { sem.Release(); }
            }).ToList();
            await Task.WhenAll(tasks);
            Store.Save();
            foreach (var r in _rowsById.Values) r.Refresh();
            foreach (var q in Queue) q.Refresh();
            var alive = songs.Count(s => Store.PeekState(s)!.LinkStatuses.Values.Any(v => v == LinkStatus.Alive));
            var dead = songs.Count(s => Store.PeekState(s)!.LinkStatuses.Values.All(v => v == LinkStatus.Dead));
            Log("info", $"Link check done: {alive} songs have a live link, {dead} have only dead links. Blocked links may still work in your browser.");
        }
        catch (Exception ex) { Log("warn", $"Link check failed: {ex.Message}"); }
        finally { IsBusy = false; Status = "Ready."; }
    }

    private void OpenLink(QueueRow? row)
    {
        if (row?.Entry.FirstLink is null) return;
        if (BrowserOpener.Open(row.Entry.FirstLink))
        {
            var st = Store.StateFor(row.Entry.Song);
            st.LastOpenedUtc = DateTime.UtcNow;
            Store.Save();
            Log("info", $"Opened link for {row.Title}. Download it in your browser — the watcher files it when it lands.");
        }
        else Log("warn", $"Could not open link for {row.Title}.");
    }

    private void OpenNextFive()
    {
        var next = Queue.Take(5).ToList();
        if (next.Count == 0) { Log("info", "Queue is empty — nothing to open."); return; }
        foreach (var row in next) OpenLink(row);
        Log("info", $"Opened {next.Count} download pages. Grab them one by one; arrivals file themselves.");
    }

    private void SetSkipped(QueueRow? row, bool skipped)
    {
        if (row is null) return;
        var st = Store.StateFor(row.Entry.Song);
        st.Skipped = skipped;
        Store.Save();
        RefreshQueue();
        RefreshStats();
        Log("info", skipped ? $"Skipped {row.Title} for now." : $"Back in the queue: {row.Title}.");
    }

    private async Task MarkGrabbedAsync(QueueRow? row)
    {
        if (row is null) return;
        var downloads = Store.Settings.DownloadsFolder;
        if (!Directory.Exists(downloads)) { Log("warn", "Downloads folder not found. Check Settings."); return; }
        IsBusy = true;
        try
        {
            var candidates = Directory.EnumerateFiles(downloads)
                .Where(AudioMetadata.IsSupported)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Take(25)
                .ToList();
            string? bestPath = null;
            var bestScore = 0.0;
            foreach (var path in candidates)
            {
                var info = AudioMetadata.Read(path);
                if (info is null) continue;
                var score = TextMatching.Similarity(TextMatching.FileTitleCandidate(info), SongMatcher.DisplayTitle(row.Entry.Song));
                if (score > bestScore) { bestScore = score; bestPath = path; }
            }
            if (bestPath is null)
            {
                Log("warn", $"No matching download found for {row.Title} yet. Download it first, then mark grabbed.");
                return;
            }
            var result = await CollectionFiler.ProcessAsync(Ctx(), bestPath, row.Entry.Song);
            Log(result.Outcome == FileOutcome.Filed || result.Outcome == FileOutcome.Replaced ? "info" : "warn",
                $"{row.Title}: {result.Message}");
            RefreshAll();
        }
        finally { IsBusy = false; }
    }

    private async Task ProcessDownloadsAsync()
    {
        var downloads = Store.Settings.DownloadsFolder;
        if (!Directory.Exists(downloads)) { Log("warn", "Downloads folder not found. Check Settings."); return; }
        IsBusy = true;
        try
        {
            var files = Directory.EnumerateFiles(downloads).Where(AudioMetadata.IsSupported).ToList();
            Log("info", $"Processing {files.Count} audio files in Downloads…");
            foreach (var f in files)
            {
                if (!File.Exists(f)) continue;
                await CollectionFiler.ProcessAsync(Ctx(), f);
            }
            RefreshAll();
            Log("info", "Downloads processing complete.");
        }
        finally { IsBusy = false; }
    }

    private async Task FileUnmatchedAsync(UnmatchedRow? row)
    {
        if (row is null) return;
        var title = row.AssignTitle.Trim();
        var song = Checklist.Songs.FirstOrDefault(s => SongMatcher.DisplayTitle(s).Equals(title, StringComparison.OrdinalIgnoreCase))
                   ?? Checklist.Songs.FirstOrDefault(s => s.Title.Equals(title, StringComparison.OrdinalIgnoreCase));
        if (song is null) { Log("warn", "Pick a checklist song for that file first."); return; }
        IsBusy = true;
        try
        {
            var result = await CollectionFiler.ProcessAsync(Ctx(), row.Item.File.Path, song);
            if (result.Outcome is FileOutcome.Filed or FileOutcome.Replaced) Unmatched.Remove(row);
            RefreshAll();
        }
        finally { IsBusy = false; }
    }

    private void SaveSettings()
    {
        Store.Save();
        StartWatcher();
        Log("info", "Settings saved.");
    }

    private void StartWatcher()
    {
        _watcher?.Dispose();
        _watcher = null;
        if (!Store.Settings.WatchDownloads) return;
        _watcher = new DownloadsWatcher(async path =>
        {
            Log("info", $"New download spotted: {Path.GetFileName(path)}. Verifying and filing…");
            await CollectionFiler.ProcessAsync(Ctx(), path);
            System.Windows.Application.Current?.Dispatcher.Invoke(RefreshAll);
        });
        _watcher.Start(Store.Settings.DownloadsFolder);
    }

    public void OnExit()
    {
        _watcher?.Dispose();
        Store.Save();
    }
}
