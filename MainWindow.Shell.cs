using System.Globalization;
using System.IO;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SSPlayer.Helpers;
using SSPlayer.Models;
using SSPlayer.Services;
using Windows.Storage.Pickers;
using WinRT.Interop;
using Win32 = SSPlayer.Helpers.Win32Interop;

namespace SSPlayer;

public sealed partial class MainWindow : Window
{
    private string _currentShellPage = "Home";
    private string _currentVideoCategory = "All";
    private bool _isVideoSubNavExpanded = false;
    private readonly Stack<string> _shellPageHistory = new();
    private string _sidebarSearchQuery = string.Empty;
    private List<string>? _cachedMusicFiles;
    private readonly Dictionary<string, List<MediaWallEntry>> _cachedVideoCategoryEntries = new(StringComparer.OrdinalIgnoreCase);
    private bool _isScanningMusic = false;
    private bool _isScanningVideo = false;
    private bool _isLoadingSettingsPage = false;

    private static readonly string[] VideoCategoryKeys =
    {
        "Movies", "TvShows", "AnimeMovies", "AnimeTvShows", "Other"
    };

    private static readonly HashSet<string> AudioFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".aac", ".m4a", ".ogg", ".opus", ".wma", ".alac", ".ape"
    };

    private static bool IsAudioExtension(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        return AudioFileExtensions.Contains(Path.GetExtension(path));
    }

    private void WireWin11ShellEvents()
    {
        NavBackButton.Click += (_, _) => HandleNavBack();
        NavHomeButton.Click += (_, _) => NavigateToShellPage("Home");
        NavMusicButton.Click += (_, _) => NavigateToShellPage("Music");
        NavVideoButton.Click += (_, _) =>
        {
            if (_currentShellPage == "Video")
            {
                _isVideoSubNavExpanded = !_isVideoSubNavExpanded;
                UpdateVideoSubNavExpansion();
            }
            else
            {
                _isVideoSubNavExpanded = true;
                _currentVideoCategory = "All";
                UpdateVideoSubNavExpansion();
                NavigateToShellPage("Video");
            }
        };
        NavVideoAllButton.Click += (_, _) => SelectVideoSubTab("All");
        NavVideoMoviesButton.Click += (_, _) => SelectVideoSubTab("Movies");
        NavVideoTvShowsButton.Click += (_, _) => SelectVideoSubTab("TvShows");
        NavVideoAnimeMoviesButton.Click += (_, _) => SelectVideoSubTab("AnimeMovies");
        NavVideoAnimeTvButton.Click += (_, _) => SelectVideoSubTab("AnimeTvShows");
        NavVideoOtherButton.Click += (_, _) => SelectVideoSubTab("Other");
        NavQueueButton.Click += (_, _) => NavigateToShellPage("Queue");
        NavPlaylistsButton.Click += (_, _) => NavigateToShellPage("Playlists");
        NavSettingsButton.Click += (_, _) => NavigateToShellPage("Settings");

        SidebarSearchBox.TextChanged += (_, _) =>
        {
            _sidebarSearchQuery = SidebarSearchBox.Text?.Trim() ?? string.Empty;
            if (_currentShellPage == "Settings" && !string.IsNullOrWhiteSpace(_sidebarSearchQuery))
            {
                NavigateToShellPage("Home");
                return;
            }
            RefreshActiveShellPage();
        };
        SidebarSearchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && !string.IsNullOrWhiteSpace(SidebarSearchBox.Text))
            {
                _sidebarSearchQuery = SidebarSearchBox.Text.Trim();
                NavigateToShellPage("Home");
                e.Handled = true;
            }
        };

        // Home "Open file(s) ▾" split button + dropdown actions
        CardOpenFileButton.Click += (_, _) => PickAndOpenMultipleFiles();
        HomeOpenFolderItem.Click += (_, _) => PickAndAddPlaylistFolder();
        CardOpenUrlButton.Click += (_, _) => ShowStreamUrlDialog();
        CardOpenIptvButton.Click += (_, _) => PickAndOpenIptv();
        OpenNetworkSharesButton.Click += (_, _) => ShowNetworkSharesDialog();
        HomeClipboardPlayItem.Click += (_, _) => PasteAndPlayClipboard();

        // Music Library
        MusicRescanButton.Click += (_, _) => RescanLibraries(music: true, video: false);
        MusicAddFolderButton.Click += (_, _) => AddCustomLibraryFolderAsync("Music");
        MusicPlayAllButton.Click += (_, _) => PlayAllMusicLibrary();

        // Video Library
        VideoRescanButton.Click += (_, _) => RescanLibraries(music: false, video: true);
        VideoAddFolderButton.Click += (_, _) => AddCustomLibraryFolderAsync(_currentVideoCategory == "All" ? "Other" : _currentVideoCategory);
        VideoEmptyAddFolderButton.Click += (_, _) => AddCustomLibraryFolderAsync(_currentVideoCategory == "All" ? "Other" : _currentVideoCategory);
        OpenMediaWallButton.Click += (_, _) => ShowMediaWallDialog();

        // Play Queue page
        QueueAddFileButton.Click += (_, _) => PickAndAddPlaylistFiles();
        QueueAddFolderButton.Click += (_, _) => PickAndAddPlaylistFolder();
        QueueClearButton.Click += (_, _) =>
        {
            _playlistService.Clear();
            UpdatePlaylistView();
            RefreshQueuePage();
            ShowToast("Play queue cleared");
        };
        QueuePageListView.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is PlaylistItem clicked)
            {
                int idx = _playlistService.Items.IndexOf(clicked);
                if (idx >= 0) _playlistService.CurrentIndex = idx;
                UpdatePlaylistSelection();
                OpenFile(clicked.FilePathOrUrl);
            }
        };

        // Playlists page
        PlaylistsNewButton.Click += (_, _) => CreateNewSavedPlaylistDialogAsync();
        PlaylistsSaveQueueButton.Click += (_, _) => SaveCurrentQueueAsPlaylistDialogAsync();
        PlaylistsLoadM3uButton.Click += (_, _) => PickAndOpenIptv();
        PlaylistsLanButton.Click += (_, _) => ShowNetworkSharesDialog();
        SavedPlaylistsListView.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is PlaylistService.SavedPlaylistSummary pl)
            {
                LoadAndPlaySavedPlaylist(pl);
            }
        };
        HomeSearchPlaylistsListView.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is PlaylistService.SavedPlaylistSummary pl)
            {
                LoadAndPlaySavedPlaylist(pl);
            }
        };
        PlaylistsPageListView.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is HistoryItem hist && !string.IsNullOrWhiteSpace(hist.FilePathOrUrl))
            {
                OpenFile(hist.FilePathOrUrl, hist.PositionSeconds > 10 ? hist.PositionSeconds : 0);
            }
        };

        // Bottom-left Now Playing cover/title button switches between Shell and Now Playing view
        NowPlayingCardButton.Click += (_, _) => ToggleNowPlayingSurface();

        // Bottom bar Shuffle & Repeat buttons
        DockShuffleButton.Click += (_, _) =>
        {
            _playlistService.IsShuffle = !_playlistService.IsShuffle;
            UpdateShuffleUi();
            _configService.Config.Shuffle = _playlistService.IsShuffle;
            _configService.SaveDebounced();
            ShowToast($"Shuffle: {(_playlistService.IsShuffle ? "On" : "Off")}");
        };

        DockRepeatButton.Click += (_, _) =>
        {
            _playlistService.RepeatMode = _playlistService.RepeatMode switch
            {
                PlaylistRepeatMode.Off => PlaylistRepeatMode.All,
                PlaylistRepeatMode.All => PlaylistRepeatMode.One,
                _ => PlaylistRepeatMode.Off
            };
            UpdateRepeatUi();
            _configService.Config.RepeatMode = _playlistService.RepeatMode.ToString();
            _configService.SaveDebounced();
            ShowToast($"Repeat: {_playlistService.RepeatMode}");
        };

        UpdateShellChromeForMode();
    }

    private void HandleNavBack()
    {
        if (HomeDashboardGrid.Visibility != Visibility.Visible)
        {
            // Return from Video / Audio Now Playing to last shell page without stopping playback
            ShowShellContainer();
            RefreshActiveShellPage();
            return;
        }

        if (_shellPageHistory.Count > 0)
        {
            string prev = _shellPageHistory.Pop();
            NavigateToShellPage(prev, pushHistory: false);
        }
        else if (!string.Equals(_currentShellPage, "Home", StringComparison.Ordinal))
        {
            NavigateToShellPage("Home", pushHistory: false);
        }
    }

    private void ShowShellContainer()
    {
        AudioModePanel.Visibility = Visibility.Collapsed;
        HomeDashboardGrid.Visibility = Visibility.Visible;
        Win32.ShowChildWindow(_videoHwnd, false);
        CloseDrawer();
        UpdateShellChromeForMode();
    }

    private void EnterMediaViewSurface(bool isAudio)
    {
        HomeDashboardGrid.Visibility = Visibility.Collapsed;
        UpdateShellChromeForMode();

        if (isAudio)
        {
            Win32.ShowChildWindow(_videoHwnd, false);
            UpdateAudioModePanel(_currentLoadedPath);
        }
        else
        {
            AudioModePanel.Visibility = Visibility.Collapsed;
            ShowVideoHost();
        }
    }

    private void ToggleNowPlayingSurface()
    {
        if (string.IsNullOrWhiteSpace(_currentLoadedPath))
        {
            ShowShellContainer();
            NavigateToShellPage("Home", pushHistory: false);
            return;
        }

        if (HomeDashboardGrid.Visibility == Visibility.Visible)
        {
            EnterMediaViewSurface(_isAudioOnlyMedia);
        }
        else
        {
            ShowShellContainer();
            RefreshActiveShellPage();
        }
    }

    private void UpdateShellChromeForMode()
    {
        bool shellVisible = HomeDashboardGrid.Visibility == Visibility.Visible;
        if (shellVisible)
        {
            TitleBarSidebarCap.Width = 248;
            TitleBarSidebarCap.Background = GetThemeBrush("AnitaleSidebarBrush");
            TitleBarNowPlayingPanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            TitleBarSidebarCap.Width = double.NaN;
            TitleBarSidebarCap.Background = new SolidColorBrush(Colors.Transparent);
            TitleBarNowPlayingPanel.Visibility = string.IsNullOrWhiteSpace(_currentLoadedPath)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
        UpdateNavBackButtonState();
    }

    private void UpdateNavBackButtonState()
    {
        if (NavBackButton == null) return;
        bool canGoBack = HomeDashboardGrid.Visibility != Visibility.Visible
            || _shellPageHistory.Count > 0
            || !string.Equals(_currentShellPage, "Home", StringComparison.Ordinal);
        NavBackButton.IsEnabled = canGoBack;
        NavBackButton.Opacity = canGoBack ? 1.0 : 0.38;
    }

    private void NavigateToShellPage(string pageName, bool pushHistory = true)
    {
        if (HomeDashboardGrid.Visibility != Visibility.Visible)
        {
            ShowShellContainer();
        }

        if (pushHistory && !string.Equals(_currentShellPage, pageName, StringComparison.Ordinal))
        {
            _shellPageHistory.Push(_currentShellPage);
        }

        _currentShellPage = pageName;

        PageHome.Visibility = pageName == "Home" ? Visibility.Visible : Visibility.Collapsed;
        PageMusicLibrary.Visibility = pageName == "Music" ? Visibility.Visible : Visibility.Collapsed;
        PageVideoLibrary.Visibility = pageName == "Video" ? Visibility.Visible : Visibility.Collapsed;
        PagePlayQueue.Visibility = pageName == "Queue" ? Visibility.Visible : Visibility.Collapsed;
        PagePlaylists.Visibility = pageName == "Playlists" ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = pageName == "Settings" ? Visibility.Visible : Visibility.Collapsed;

        UpdateSidebarNavSelectionVisuals();
        UpdateNavBackButtonState();
        RefreshActiveShellPage();
    }

    private void RefreshActiveShellPage()
    {
        switch (_currentShellPage)
        {
            case "Home":
                RefreshHomeDashboard();
                break;
            case "Music":
                RefreshMusicLibraryPage();
                break;
            case "Video":
                RefreshVideoLibraryPage();
                break;
            case "Queue":
                RefreshQueuePage();
                break;
            case "Playlists":
                RefreshPlaylistsPage();
                break;
            case "Settings":
                LoadInlineSettingsState();
                break;
        }
    }

    private void UpdateSidebarNavSelectionVisuals()
    {
        var activeBg = GetThemeBrush("AnitaleMutedSurfaceBrush");
        var transparent = new SolidColorBrush(Colors.Transparent);

        void SetState(Button btn, Border indicator, bool active)
        {
            btn.Background = active ? activeBg : transparent;
            indicator.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }

        SetState(NavHomeButton, NavHomeIndicator, _currentShellPage == "Home");
        SetState(NavMusicButton, NavMusicIndicator, _currentShellPage == "Music");
        SetState(NavVideoButton, NavVideoIndicator, _currentShellPage == "Video");
        SetState(NavQueueButton, NavQueueIndicator, _currentShellPage == "Queue");
        SetState(NavPlaylistsButton, NavPlaylistsIndicator, _currentShellPage == "Playlists");
        SetState(NavSettingsButton, NavSettingsIndicator, _currentShellPage == "Settings");

        bool inVideo = _currentShellPage == "Video";
        SetState(NavVideoAllButton, NavVideoAllIndicator, inVideo && _currentVideoCategory == "All");
        SetState(NavVideoMoviesButton, NavVideoMoviesIndicator, inVideo && _currentVideoCategory == "Movies");
        SetState(NavVideoTvShowsButton, NavVideoTvShowsIndicator, inVideo && _currentVideoCategory == "TvShows");
        SetState(NavVideoAnimeMoviesButton, NavVideoAnimeMoviesIndicator, inVideo && _currentVideoCategory == "AnimeMovies");
        SetState(NavVideoAnimeTvButton, NavVideoAnimeTvIndicator, inVideo && _currentVideoCategory == "AnimeTvShows");
        SetState(NavVideoOtherButton, NavVideoOtherIndicator, inVideo && _currentVideoCategory == "Other");
        UpdateVideoSubNavExpansion();
    }

    private void SelectVideoSubTab(string category)
    {
        _currentVideoCategory = category;
        _isVideoSubNavExpanded = true;
        NavigateToShellPage("Video");
    }

    private void UpdateVideoSubNavExpansion()
    {
        if (VideoSubNavPanel == null || NavVideoChevronIcon == null) return;
        VideoSubNavPanel.Visibility = _isVideoSubNavExpanded ? Visibility.Visible : Visibility.Collapsed;
        NavVideoChevronIcon.Glyph = _isVideoSubNavExpanded ? "\uE70D" : "\uE76C";
    }

    private void UpdateBottomNowPlayingBar(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            BottomMediaTitleText.Text = "SS Player";
            BottomMediaSubtitleText.Text = "Select a file to play";
            BottomCoverImage.Visibility = Visibility.Collapsed;
            BottomCoverFallbackIcon.Visibility = Visibility.Visible;
            BottomCoverFallbackIcon.Glyph = "\uE8D6";
            BottomAnimeFillerBadge.Visibility = Visibility.Collapsed;
            return;
        }

        string displayTitle = _configService.Config.CleanMediaTitles && File.Exists(path)
            ? _mediaWallService.CleanTitle(path)
            : Path.GetFileNameWithoutExtension(path);
        if (string.IsNullOrWhiteSpace(displayTitle))
            displayTitle = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(displayTitle))
            displayTitle = path;

        string? coverPath;
        if (_isAudioOnlyMedia)
        {
            var meta = _lyricsService.ReadAudioMetadata(path);
            if (!string.IsNullOrWhiteSpace(meta.Title))
                displayTitle = meta.Title;

            string? folderName = Path.GetFileName(Path.GetDirectoryName(path));
            string ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(meta.Artist) && !string.IsNullOrWhiteSpace(meta.Album))
                BottomMediaSubtitleText.Text = $"{meta.Artist} • {meta.Album}";
            else if (!string.IsNullOrWhiteSpace(meta.Artist))
                BottomMediaSubtitleText.Text = meta.Artist;
            else
                BottomMediaSubtitleText.Text = !string.IsNullOrWhiteSpace(folderName)
                    ? $"{folderName} • {ext}"
                    : $"{ext} Audio";

            BottomCoverFallbackIcon.Glyph = "\uE8D6";
            coverPath = meta.CoverPath;
        }
        else
        {
            string? folderName = Path.GetFileName(Path.GetDirectoryName(path));
            string ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            BottomMediaSubtitleText.Text = !string.IsNullOrWhiteSpace(folderName)
                ? $"{folderName} • {(string.IsNullOrWhiteSpace(ext) ? "Stream" : ext)}"
                : "Video Playback";
            BottomCoverFallbackIcon.Glyph = "\uE714";
            coverPath = _thumbnailService.FindCachedThumbnail(path);
        }

        BottomMediaTitleText.Text = displayTitle;
        if (!string.IsNullOrEmpty(coverPath) && File.Exists(coverPath))
        {
            try
            {
                BottomCoverImage.Source = new BitmapImage(new Uri(coverPath));
                BottomCoverImage.Visibility = Visibility.Visible;
                BottomCoverFallbackIcon.Visibility = Visibility.Collapsed;
            }
            catch
            {
                BottomCoverImage.Visibility = Visibility.Collapsed;
                BottomCoverFallbackIcon.Visibility = Visibility.Visible;
            }
        }
        else
        {
            BottomCoverImage.Visibility = Visibility.Collapsed;
            BottomCoverFallbackIcon.Visibility = Visibility.Visible;
        }
    }

    private void RefreshHomeDashboard()
    {
        if (BookmarksRepeater == null) return;

        var bookmarks = _bookmarkService.LoadBookmarks();
        if (!string.IsNullOrWhiteSpace(_sidebarSearchQuery))
        {
            bookmarks = bookmarks
                .Where(b => b.Title.Contains(_sidebarSearchQuery, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        var cards = new List<ShellMediaCardItem>();
        foreach (var bm in bookmarks.Take(24))
        {
            bool isAudio = IsAudioExtension(bm.FilePathOrUrl);
            string? thumbPath = bm.ThumbnailPath;
            if (string.IsNullOrEmpty(thumbPath) || !File.Exists(thumbPath))
                thumbPath = _thumbnailService.FindCachedThumbnail(bm.FilePathOrUrl);
            if (string.IsNullOrEmpty(thumbPath) && isAudio)
                thumbPath = _lyricsService.FindOrExtractCoverImage(bm.FilePathOrUrl);

            var filler = _anitaleFillerService.TryGetCachedEpisodeFiller(bm.FilePathOrUrl);
            cards.Add(new ShellMediaCardItem
            {
                Title = bm.Title,
                FilePath = bm.FilePathOrUrl,
                ImagePath = thumbPath,
                FallbackGlyph = isAudio ? "\uE8D6" : "\uE714",
                ResumePositionSeconds = bm.PositionSeconds,
                IsAudio = isAudio,
                FillerKind = filler?.Kind ?? AnimeFillerKind.Unknown,
                FillerBadgeText = filler?.BadgeLabel ?? string.Empty,
                FillerTooltip = filler?.TooltipText ?? string.Empty
            });
        }

        BookmarksRepeater.ItemsSource = cards;
        ContinueWatchingSection.Visibility = cards.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (!string.IsNullOrWhiteSpace(_sidebarSearchQuery))
        {
            _ = RefreshHomeGlobalSearchSectionAsync(cards.Count > 0);
        }
        else
        {
            HomeGlobalSearchSection.Visibility = Visibility.Collapsed;
            HomeEmptyHint.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private async Task RefreshHomeGlobalSearchSectionAsync(bool hasBookmarkMatches)
    {
        string query = _sidebarSearchQuery;
        if (string.IsNullOrWhiteSpace(query))
        {
            HomeGlobalSearchSection.Visibility = Visibility.Collapsed;
            return;
        }

        await EnsureMusicLibraryScannedAsync();
        await EnsureVideoCategoryScannedAsync("All");

        if (!string.Equals(query, _sidebarSearchQuery, StringComparison.Ordinal))
            return;

        var musicMatches = (_cachedMusicFiles ?? new List<string>())
            .Where(p => Path.GetFileName(p).Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(24)
            .Select(CreateMusicCardItem)
            .ToList();

        var videoMatches = GetEntriesForVideoCategory("All")
            .Where(e => e.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                     || Path.GetFileName(e.FilePath).Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(24)
            .Select(CreateVideoCardItem)
            .ToList();

        var playlistMatches = _playlistService.ListSavedPlaylists()
            .Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();

        HomeSearchMusicRepeater.ItemsSource = musicMatches;
        HomeSearchMusicPanel.Visibility = musicMatches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        HomeSearchVideoRepeater.ItemsSource = videoMatches;
        HomeSearchVideoPanel.Visibility = videoMatches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        HomeSearchPlaylistsListView.ItemsSource = playlistMatches;
        HomeSearchPlaylistsPanel.Visibility = playlistMatches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        bool anyGlobal = musicMatches.Count > 0 || videoMatches.Count > 0 || playlistMatches.Count > 0;
        HomeGlobalSearchSection.Visibility = anyGlobal ? Visibility.Visible : Visibility.Collapsed;
        HomeEmptyHint.Visibility = (!hasBookmarkMatches && !anyGlobal) ? Visibility.Visible : Visibility.Collapsed;
    }

    private ShellMediaCardItem CreateMusicCardItem(string path)
    {
        var meta = _lyricsService.ReadAudioMetadata(path);
        string title = !string.IsNullOrWhiteSpace(meta.Title)
            ? meta.Title
            : (_configService.Config.CleanMediaTitles ? _mediaWallService.CleanTitle(path) : Path.GetFileNameWithoutExtension(path));
        return new ShellMediaCardItem
        {
            Title = title,
            Subtitle = meta.Artist ?? string.Empty,
            FilePath = path,
            ImagePath = meta.CoverPath,
            FallbackGlyph = "\uE8D6",
            IsAudio = true
        };
    }

    private ShellMediaCardItem CreateVideoCardItem(MediaWallEntry entry)
    {
        var filler = _anitaleFillerService.TryGetCachedEpisodeFiller(entry.FilePath);
        return new ShellMediaCardItem
        {
            Title = entry.Title,
            FilePath = entry.FilePath,
            ImagePath = entry.PosterPath ?? _thumbnailService.FindCachedThumbnail(entry.FilePath),
            FallbackGlyph = "\uE714",
            IsAudio = false,
            FillerKind = filler?.Kind ?? AnimeFillerKind.Unknown,
            FillerBadgeText = filler?.BadgeLabel ?? string.Empty,
            FillerTooltip = filler?.TooltipText ?? string.Empty
        };
    }

    private void MediaSquareCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ShellMediaCardItem card && !string.IsNullOrWhiteSpace(card.FilePath))
        {
            if (card.ResumePositionSeconds <= 0)
            {
                var plItem = _playlistService.AddFile(card.FilePath);
                _playlistService.CurrentIndex = _playlistService.Items.IndexOf(plItem);
                UpdatePlaylistView();
            }
            OpenFile(card.FilePath, card.ResumePositionSeconds);
        }
    }

    private void MediaSquareCard_RightTapped(object sender, Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not ShellMediaCardItem card || string.IsNullOrWhiteSpace(card.FilePath))
            return;

        var menu = new MenuFlyout();
        var playItem = new MenuFlyoutItem { Text = "Play" };
        playItem.Click += (_, _) => OpenFile(card.FilePath, card.ResumePositionSeconds);
        menu.Items.Add(playItem);

        var queueItem = new MenuFlyoutItem { Text = "Add to Play queue" };
        queueItem.Click += (_, _) =>
        {
            _playlistService.AddFile(card.FilePath);
            UpdatePlaylistView();
            ShowToast($"Added to queue: {card.Title}");
        };
        menu.Items.Add(queueItem);

        var addPlaylistSub = new MenuFlyoutSubItem { Text = "Add to playlist" };
        var savedPlaylists = _playlistService.ListSavedPlaylists();
        foreach (var pl in savedPlaylists)
        {
            var plMenu = new MenuFlyoutItem { Text = pl.Name };
            string targetPl = pl.FilePath;
            plMenu.Click += (_, _) =>
            {
                if (_playlistService.AddFileToSavedPlaylist(targetPl, card.FilePath))
                {
                    if (_currentShellPage == "Playlists") RefreshPlaylistsPage();
                    ShowToast($"Added to \"{pl.Name}\"");
                }
            };
            addPlaylistSub.Items.Add(plMenu);
        }
        if (savedPlaylists.Count > 0)
            addPlaylistSub.Items.Add(new MenuFlyoutSeparator());

        var newPlItem = new MenuFlyoutItem { Text = "+ New playlist with this item..." };
        newPlItem.Click += (_, _) => CreateNewSavedPlaylistDialogAsync(card.FilePath);
        addPlaylistSub.Items.Add(newPlItem);
        menu.Items.Add(addPlaylistSub);

        menu.ShowAt(fe, e.GetPosition(fe));
        e.Handled = true;
    }

    private List<string> GetVideoCategoryFolders(string category)
    {
        var folders = new List<string>();
        if (string.Equals(category, "All", StringComparison.OrdinalIgnoreCase))
        {
            foreach (string key in VideoCategoryKeys)
            {
                foreach (string f in GetVideoCategoryFolders(key))
                {
                    if (!folders.Contains(f, StringComparer.OrdinalIgnoreCase))
                        folders.Add(f);
                }
            }
            return folders;
        }

        // Only "Other" includes the Windows default Videos library by default
        if (string.Equals(category, "Other", StringComparison.OrdinalIgnoreCase))
        {
            string sysVideos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if (!string.IsNullOrWhiteSpace(sysVideos) && Directory.Exists(sysVideos))
                folders.Add(sysVideos);

            // Preserve legacy MediaLibraryFolders under "Other" if VideoCategoryFolders["Other"] is empty
            if (_configService.Config.VideoCategoryFolders != null &&
                (!_configService.Config.VideoCategoryFolders.TryGetValue("Other", out var otherList) || otherList.Count == 0) &&
                _configService.Config.MediaLibraryFolders != null)
            {
                foreach (string legacy in _configService.Config.MediaLibraryFolders)
                {
                    if (!string.IsNullOrWhiteSpace(legacy) && Directory.Exists(legacy) &&
                        !folders.Contains(legacy, StringComparer.OrdinalIgnoreCase))
                    {
                        folders.Add(legacy);
                    }
                }
            }
        }

        if (_configService.Config.VideoCategoryFolders != null &&
            _configService.Config.VideoCategoryFolders.TryGetValue(category, out var catList) &&
            catList != null)
        {
            foreach (string f in catList)
            {
                if (!string.IsNullOrWhiteSpace(f) && Directory.Exists(f) &&
                    !folders.Contains(f, StringComparer.OrdinalIgnoreCase))
                {
                    folders.Add(f);
                }
            }
        }

        return folders;
    }

    private List<string> GetEffectiveLibraryFolders(bool isMusic)
    {
        if (!isMusic) return GetVideoCategoryFolders("All");

        var folders = new List<string>();
        string special = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        if (!string.IsNullOrWhiteSpace(special) && Directory.Exists(special))
            folders.Add(special);

        if (_configService.Config.MediaLibraryFolders != null)
        {
            foreach (string f in _configService.Config.MediaLibraryFolders)
            {
                if (!string.IsNullOrWhiteSpace(f) && Directory.Exists(f) &&
                    !folders.Contains(f, StringComparer.OrdinalIgnoreCase))
                {
                    folders.Add(f);
                }
            }
        }
        return folders;
    }

    private async Task EnsureMusicLibraryScannedAsync()
    {
        if (_cachedMusicFiles != null || _isScanningMusic) return;

        _isScanningMusic = true;
        if (MusicLibraryCountText != null)
            MusicLibraryCountText.Text = "Scanning music folders...";

        var folders = GetEffectiveLibraryFolders(isMusic: true);
        _cachedMusicFiles = await Task.Run(() =>
        {
            var found = new List<string>();
            var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true };
            foreach (string folder in folders)
            {
                try
                {
                    foreach (string file in Directory.EnumerateFiles(folder, "*", opts))
                    {
                        if (IsAudioExtension(file))
                        {
                            found.Add(file);
                            if (found.Count >= 1000) break;
                        }
                    }
                }
                catch { }
                if (found.Count >= 1000) break;
            }
            return found;
        }).ConfigureAwait(true);

        _isScanningMusic = false;
    }

    private List<MediaWallEntry> GetEntriesForVideoCategory(string category)
    {
        if (string.Equals(category, "All", StringComparison.OrdinalIgnoreCase))
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var combined = new List<MediaWallEntry>();
            foreach (string key in VideoCategoryKeys)
            {
                if (_cachedVideoCategoryEntries.TryGetValue(key, out var list))
                {
                    foreach (var entry in list)
                    {
                        if (seen.Add(entry.FilePath))
                            combined.Add(entry);
                    }
                }
            }
            return combined;
        }

        return _cachedVideoCategoryEntries.TryGetValue(category, out var catEntries)
            ? catEntries
            : new List<MediaWallEntry>();
    }

    private async Task EnsureVideoCategoryScannedAsync(string category)
    {
        if (_isScanningVideo) return;

        if (string.Equals(category, "All", StringComparison.OrdinalIgnoreCase))
        {
            var missing = VideoCategoryKeys.Where(k => !_cachedVideoCategoryEntries.ContainsKey(k)).ToList();
            if (missing.Count == 0) return;

            _isScanningVideo = true;
            if (VideoLibraryCountText != null)
                VideoLibraryCountText.Text = "Scanning all video folders...";

            await Task.Run(() =>
            {
                foreach (string key in missing)
                {
                    var folders = GetVideoCategoryFolders(key);
                    _cachedVideoCategoryEntries[key] = folders.Count == 0
                        ? new List<MediaWallEntry>()
                        : _mediaWallService.ScanFolders(folders, 600);
                }
            }).ConfigureAwait(true);

            _isScanningVideo = false;
            return;
        }

        if (_cachedVideoCategoryEntries.ContainsKey(category)) return;

        _isScanningVideo = true;
        if (VideoLibraryCountText != null)
            VideoLibraryCountText.Text = $"Scanning {GetVideoCategoryDisplayName(category)}...";

        var catFolders = GetVideoCategoryFolders(category);
        var scanned = catFolders.Count == 0
            ? new List<MediaWallEntry>()
            : await Task.Run(() => _mediaWallService.ScanFolders(catFolders, 600)).ConfigureAwait(true);

        _cachedVideoCategoryEntries[category] = scanned;
        _isScanningVideo = false;
    }

    private static string GetVideoCategoryDisplayName(string category) => category switch
    {
        "Movies" => "Movies",
        "TvShows" => "TV Shows",
        "AnimeMovies" => "Anime Movies",
        "AnimeTvShows" => "Anime TV Shows",
        "Other" => "Other",
        _ => "All Videos"
    };

    private void RescanLibraries(bool music, bool video)
    {
        if (music) _cachedMusicFiles = null;
        if (video) _cachedVideoCategoryEntries.Clear();
        RefreshActiveShellPage();
        ShowToast("Rescanning media libraries...");
    }

    private async void RefreshMusicLibraryPage()
    {
        await EnsureMusicLibraryScannedAsync();
        if (_cachedMusicFiles == null) return;

        var items = _cachedMusicFiles.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(_sidebarSearchQuery))
        {
            items = items.Where(p => Path.GetFileName(p).Contains(_sidebarSearchQuery, StringComparison.OrdinalIgnoreCase));
        }

        var cards = await Task.Run(() => items.Select(CreateMusicCardItem).ToList()).ConfigureAwait(true);
        MusicLibraryCountText.Text = $"{cards.Count} track(s) across Music & custom folders";
        MusicLibraryRepeater.ItemsSource = cards;
        MusicLibraryEmptyText.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RefreshVideoLibraryPage()
    {
        string cat = _currentVideoCategory;
        string displayName = GetVideoCategoryDisplayName(cat);
        VideoLibraryTitleText.Text = displayName;

        await EnsureVideoCategoryScannedAsync(cat);
        if (!string.Equals(cat, _currentVideoCategory, StringComparison.Ordinal)) return;

        var folders = GetVideoCategoryFolders(cat);
        var rawEntries = GetEntriesForVideoCategory(cat);

        var items = rawEntries.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(_sidebarSearchQuery))
        {
            items = items.Where(e => e.Title.Contains(_sidebarSearchQuery, StringComparison.OrdinalIgnoreCase)
                                  || Path.GetFileName(e.FilePath).Contains(_sidebarSearchQuery, StringComparison.OrdinalIgnoreCase));
        }

        var cards = items.Select(CreateVideoCardItem).ToList();
        VideoLibraryRepeater.ItemsSource = cards;

        if (folders.Count == 0 && cat != "All")
        {
            VideoLibraryCountText.Text = $"No folder selected for {displayName}";
            VideoLibraryEmptyTitleText.Text = $"No folder selected for {displayName}";
            VideoLibraryEmptyDescText.Text = $"Please add at least one folder for {displayName} to display your videos here.";
            VideoEmptyAddFolderButton.Visibility = Visibility.Visible;
            VideoLibraryEmptyPanel.Visibility = Visibility.Visible;
        }
        else if (cards.Count == 0)
        {
            VideoLibraryCountText.Text = $"0 video(s) in {displayName}";
            VideoLibraryEmptyTitleText.Text = $"No videos found in {displayName}";
            VideoLibraryEmptyDescText.Text = string.IsNullOrWhiteSpace(_sidebarSearchQuery)
                ? "No supported video files were found in the configured folders. Click \"Add folder\" to include another directory."
                : $"No videos in {displayName} match \"{_sidebarSearchQuery}\".";
            VideoEmptyAddFolderButton.Visibility = cat == "All" ? Visibility.Collapsed : Visibility.Visible;
            VideoLibraryEmptyPanel.Visibility = Visibility.Visible;
        }
        else
        {
            VideoLibraryEmptyPanel.Visibility = Visibility.Collapsed;
            VideoLibraryCountText.Text = $"{cards.Count} video(s) in {displayName}";

            // Automatically fetch Anitale filler badges in the background for Anime categories
            if (cat is "AnimeMovies" or "AnimeTvShows")
            {
                _ = PrefetchAnimeFillerBadgesForCardsAsync(cards, cat);
            }
        }
    }

    private async Task PrefetchAnimeFillerBadgesForCardsAsync(List<ShellMediaCardItem> cards, string category)
    {
        bool anyUpdated = false;
        foreach (var card in cards.Take(48))
        {
            if (!string.Equals(_currentVideoCategory, category, StringComparison.Ordinal) || _currentShellPage != "Video")
                return;

            var cached = _anitaleFillerService.TryGetCachedEpisodeFiller(card.FilePath);
            if (cached != null) continue;

            try
            {
                var info = await _anitaleFillerService.GetEpisodeFillerAsync(card.FilePath).ConfigureAwait(true);
                if (info != null && info.IsKnown)
                {
                    card.FillerKind = info.Kind;
                    card.FillerBadgeText = info.BadgeLabel;
                    card.FillerTooltip = info.TooltipText;
                    anyUpdated = true;
                }
            }
            catch
            {
                // Ignore network/offline errors silently
            }
        }

        if (anyUpdated && _currentShellPage == "Video" && string.Equals(_currentVideoCategory, category, StringComparison.Ordinal))
        {
            VideoLibraryRepeater.ItemsSource = null;
            VideoLibraryRepeater.ItemsSource = cards;
        }
    }

    private void RefreshQueuePage()
    {
        if (QueuePageListView == null) return;
        UpdatePlaylistFillerBadgesFromCache();

        IEnumerable<PlaylistItem> items = _playlistService.Items;
        if (!string.IsNullOrWhiteSpace(_sidebarSearchQuery))
        {
            items = items.Where(i => i.Title.Contains(_sidebarSearchQuery, StringComparison.OrdinalIgnoreCase));
        }
        var list = items.ToList();
        QueuePageListView.ItemsSource = null;
        QueuePageListView.ItemsSource = list;
        QueuePageCountText.Text = $"{_playlistService.Items.Count} item(s) in play queue";
    }

    private void RefreshPlaylistsPage()
    {
        if (SavedPlaylistsListView != null)
        {
            var saved = _playlistService.ListSavedPlaylists();
            if (!string.IsNullOrWhiteSpace(_sidebarSearchQuery))
            {
                saved = saved.Where(p => p.Name.Contains(_sidebarSearchQuery, StringComparison.OrdinalIgnoreCase)).ToList();
            }
            SavedPlaylistsListView.ItemsSource = null;
            SavedPlaylistsListView.ItemsSource = saved;
            SavedPlaylistsEmptyText.Visibility = saved.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        if (PlaylistsPageListView != null)
        {
            var history = _historyService.GetHistory(_sidebarSearchQuery);
            PlaylistsPageListView.ItemsSource = null;
            PlaylistsPageListView.ItemsSource = history;
        }
    }

    private void LoadAndPlaySavedPlaylist(PlaylistService.SavedPlaylistSummary pl)
    {
        if (!File.Exists(pl.FilePath)) return;
        _playlistService.Clear();
        int loaded = _playlistService.LoadM3u(pl.FilePath);
        UpdatePlaylistView();
        if (loaded > 0 && _playlistService.Items.Count > 0)
        {
            _playlistService.CurrentIndex = 0;
            OpenFile(_playlistService.Items[0].FilePathOrUrl);
            ShowToast($"Playing playlist: {pl.Name}");
        }
        else
        {
            ShowToast($"Playlist \"{pl.Name}\" is empty");
        }
    }

    private async void CreateNewSavedPlaylistDialogAsync(string? initialMediaPath = null)
    {
        var input = new TextBox { PlaceholderText = "Playlist name (e.g. Anime OST, Favorites)" };
        var dialog = new ContentDialog
        {
            Title = "New Playlist",
            Content = input,
            PrimaryButtonText = "Create",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot
        };

        var result = await ShowContentDialogSafeAsync(dialog);
        if (result != ContentDialogResult.Primary) return;

        string name = string.IsNullOrWhiteSpace(input.Text) ? "New Playlist" : input.Text.Trim();
        var items = string.IsNullOrWhiteSpace(initialMediaPath)
            ? Array.Empty<string>()
            : new[] { initialMediaPath };
        _playlistService.CreateOrSavePlaylist(name, items);
        if (_currentShellPage == "Playlists") RefreshPlaylistsPage();
        ShowToast($"Created playlist \"{name}\"");
    }

    private async void SaveCurrentQueueAsPlaylistDialogAsync()
    {
        if (_playlistService.Items.Count == 0)
        {
            ShowToast("Play queue is empty", InfoBarSeverity.Warning);
            return;
        }

        var input = new TextBox { PlaceholderText = "Playlist name", Text = $"Queue {DateTime.Now:yyyy-MM-dd HH-mm}" };
        var dialog = new ContentDialog
        {
            Title = "Save Play Queue as Playlist",
            Content = input,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot
        };

        var result = await ShowContentDialogSafeAsync(dialog);
        if (result != ContentDialogResult.Primary) return;

        string name = string.IsNullOrWhiteSpace(input.Text) ? "Saved Queue" : input.Text.Trim();
        _playlistService.CreateOrSavePlaylist(name, _playlistService.Items.Select(i => i.FilePathOrUrl));
        if (_currentShellPage == "Playlists") RefreshPlaylistsPage();
        ShowToast($"Saved playlist \"{name}\" ({_playlistService.Items.Count} items)");
    }

    private void DeleteSavedPlaylistButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string path)
        {
            if (_playlistService.DeleteSavedPlaylist(path))
            {
                RefreshPlaylistsPage();
                ShowToast("Playlist deleted");
            }
        }
    }

    private void RemoveLibraryFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ShellLibraryFolderItem item)
        {
            bool changed = false;
            if (string.Equals(item.CategoryKey, "Music", StringComparison.OrdinalIgnoreCase))
            {
                changed = _configService.Config.MediaLibraryFolders.RemoveAll(
                    f => string.Equals(f, item.Path, StringComparison.OrdinalIgnoreCase)) > 0;
                _cachedMusicFiles = null;
            }
            else if (_configService.Config.VideoCategoryFolders != null &&
                     _configService.Config.VideoCategoryFolders.TryGetValue(item.CategoryKey, out var list) &&
                     list != null)
            {
                changed = list.RemoveAll(f => string.Equals(f, item.Path, StringComparison.OrdinalIgnoreCase)) > 0;
                _cachedVideoCategoryEntries.Remove(item.CategoryKey);
            }

            if (changed)
            {
                _configService.SaveImmediate();
                LoadInlineSettingsState();
                ShowToast($"Removed folder: {Path.GetFileName(item.Path)}");
            }
        }
    }

    private void PlayAllMusicLibrary()
    {
        if (_cachedMusicFiles == null || _cachedMusicFiles.Count == 0)
        {
            NavigateToShellPage("Music");
            ShowToast("No tracks scanned yet");
            return;
        }

        _playlistService.Clear();
        _playlistService.AddFiles(_cachedMusicFiles);
        if (_playlistService.Items.Count > 0)
        {
            _playlistService.CurrentIndex = 0;
            UpdatePlaylistView();
            OpenFile(_playlistService.Items[0].FilePathOrUrl);
        }
    }

    private async void AddCustomLibraryFolderAsync(string? targetCategory = null)
    {
        string category = !string.IsNullOrWhiteSpace(targetCategory)
            ? targetCategory
            : (SettingsLibraryCategoryComboBox?.SelectedItem is ComboBoxItem cbi && cbi.Tag is string tag ? tag : "Other");

        var picker = new FolderPicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.SuggestedStartLocation = string.Equals(category, "Music", StringComparison.OrdinalIgnoreCase)
            ? PickerLocationId.MusicLibrary
            : PickerLocationId.VideosLibrary;
        picker.FileTypeFilter.Add("*");

        var folder = await picker.PickSingleFolderAsync();
        if (folder == null) return;

        if (string.Equals(category, "Music", StringComparison.OrdinalIgnoreCase))
        {
            if (!_configService.Config.MediaLibraryFolders.Contains(folder.Path, StringComparer.OrdinalIgnoreCase))
            {
                _configService.Config.MediaLibraryFolders.Add(folder.Path);
                _configService.SaveImmediate();
            }
            _cachedMusicFiles = null;
        }
        else
        {
            _configService.Config.VideoCategoryFolders ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (!_configService.Config.VideoCategoryFolders.TryGetValue(category, out var list) || list == null)
            {
                list = new List<string>();
                _configService.Config.VideoCategoryFolders[category] = list;
            }
            if (!list.Contains(folder.Path, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(folder.Path);
                _configService.SaveImmediate();
            }
            _cachedVideoCategoryEntries.Remove(category);
        }

        RefreshActiveShellPage();
        if (_currentShellPage == "Settings")
            LoadInlineSettingsState();
        ShowToast($"Added folder to {GetVideoCategoryDisplayName(category)}: {folder.Name}");
    }

    private async void PickAndOpenMultipleFiles()
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;
        foreach (string ext in new[] { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".ts", ".m2ts", ".mp3", ".flac", ".m4a", ".wav", ".opus", "*" })
        {
            picker.FileTypeFilter.Add(ext);
        }

        var files = await picker.PickMultipleFilesAsync();
        if (files == null || files.Count == 0) return;

        if (files.Count == 1)
        {
            string path = files[0].Path;
            var item = _playlistService.AddFile(path);
            _playlistService.CurrentIndex = _playlistService.Items.IndexOf(item);
            UpdatePlaylistView();
            OpenFile(path, autoLoadFolder: true);
        }
        else
        {
            int firstIdx = _playlistService.Items.Count;
            _playlistService.AddFiles(files.Select(f => f.Path));
            _playlistService.CurrentIndex = firstIdx;
            UpdatePlaylistView();
            OpenFile(files[0].Path, autoLoadFolder: false);
        }
    }

    // ── Inline Settings Wiring (Real-time Win11 Media Player Settings) ──

    private void WireInlineSettingsEvents()
    {
        SettingsUiStyleComboBox.SelectionChanged += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            if (SettingsUiStyleComboBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is string style)
            {
                _configService.Config.UiStyle = style;
                if (string.Equals(_configService.Config.AccentColorHex, "Anitale", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(_configService.Config.AccentColorHex, "Win11", StringComparison.OrdinalIgnoreCase))
                {
                    _configService.Config.AccentColorHex = style == "Anitale" ? "Anitale" : "Win11";
                }
                _configService.SaveDebounced();
                AnitaleThemeHelper.ApplySkin(style);
                var currentReq = RootGrid.RequestedTheme;
                var activeActual = RootGrid.ActualTheme;
                RootGrid.RequestedTheme = activeActual == ElementTheme.Light ? ElementTheme.Dark : ElementTheme.Light;
                RootGrid.RequestedTheme = currentReq;
                OnActualThemeChanged();
            }
        };

        SettingsThemeComboBox.SelectionChanged += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            if (SettingsThemeComboBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is string themeTag)
                SetTheme(themeTag);
        };

        SettingsAccentComboBox.SelectionChanged += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            if (SettingsAccentComboBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is string accHex)
            {
                _configService.Config.AccentColorHex = accHex;
                _configService.SaveDebounced();
                ApplyAccentColor(accHex);
            }
        };

        SettingsLanguageComboBox.SelectionChanged += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            if (SettingsLanguageComboBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is string lang)
            {
                _configService.Config.Language = lang;
                _configService.SaveDebounced();
                ApplyLocalization(lang);
            }
        };

        SettingsResumeComboBox.SelectionChanged += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            if (SettingsResumeComboBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is string rb)
            {
                _configService.Config.ResumeBehavior = rb;
                _configService.SaveDebounced();
            }
        };

        SettingsSkipIntroBox.ValueChanged += (_, args) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage || double.IsNaN(args.NewValue)) return;
            _configService.Config.SkipIntroSeconds = (int)Math.Clamp(args.NewValue, 5, 300);
            _configService.SaveDebounced();
        };

        SettingsCleanTitlesToggle.Toggled += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            _configService.Config.CleanMediaTitles = SettingsCleanTitlesToggle.IsOn;
            _configService.SaveDebounced();
            UpdatePlaylistView();
            RefreshHomeDashboard();
        };

        SettingsCleanShotToggle.Toggled += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            _configService.Config.CleanScreenshot = SettingsCleanShotToggle.IsOn;
            _configService.SaveDebounced();
        };

        SettingsAmbilightToggle.Toggled += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            _configService.Config.AmbilightEnabled = SettingsAmbilightToggle.IsOn;
            _configService.SaveDebounced();
            ApplyAmbilightVisual(SettingsAmbilightToggle.IsOn);
        };

        SettingsAudioPauseToggle.Toggled += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            _configService.Config.AutoPauseOnAudioDisconnect = SettingsAudioPauseToggle.IsOn;
            _configService.SaveDebounced();
        };

        SettingsBatterySaverToggle.Toggled += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            _configService.Config.BatterySaverOptimization = SettingsBatterySaverToggle.IsOn;
            _configService.SaveDebounced();
        };

        SettingsTrayToggle.Toggled += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            _configService.Config.MinimizeToTray = SettingsTrayToggle.IsOn;
            _trayIcon.SetVisible(SettingsTrayToggle.IsOn);
            _configService.SaveDebounced();
        };

        SettingsGamepadToggle.Toggled += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            _configService.Config.GamepadEnabled = SettingsGamepadToggle.IsOn;
            _gamepadHelper.IsEnabled = SettingsGamepadToggle.IsOn;
            _configService.SaveDebounced();
        };

        SettingsDiscordToggle.Toggled += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            _configService.Config.DiscordRichPresence = SettingsDiscordToggle.IsOn;
            _discordRpcService.IsEnabled = SettingsDiscordToggle.IsOn;
            if (!SettingsDiscordToggle.IsOn) _discordRpcService.ClearPresence();
            _configService.SaveDebounced();
        };

        SettingsWebPortBox.ValueChanged += (_, args) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage || double.IsNaN(args.NewValue)) return;
            _configService.Config.WebRemotePort = (int)Math.Clamp(args.NewValue, 1024, 65535);
            _configService.SaveDebounced();
        };

        SettingsWebhookToggle.Toggled += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            _configService.Config.WebhookEnabled = SettingsWebhookToggle.IsOn;
            _webhookService.IsEnabled = SettingsWebhookToggle.IsOn;
            _configService.SaveDebounced();
        };

        SettingsWebhookUrlBox.TextChanged += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            string url = SettingsWebhookUrlBox.Text?.Trim() ?? string.Empty;
            _configService.Config.WebhookUrl = url;
            _webhookService.EndpointUrl = url;
            _configService.SaveDebounced();
        };

        SettingsTmdbKeyBox.TextChanged += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            _configService.Config.TmdbApiKey = SettingsTmdbKeyBox.Text?.Trim() ?? string.Empty;
            _configService.SaveDebounced();
        };

        SettingsTranslateEndpointBox.TextChanged += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            _configService.Config.TranslationEndpoint = SettingsTranslateEndpointBox.Text?.Trim() ?? string.Empty;
            _configService.SaveDebounced();
        };

        SettingsLibraryCategoryComboBox.SelectionChanged += (_, _) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            RefreshSettingsLibraryFoldersList();
        };
        SettingsRescanLibrariesButton.Click += (_, _) => RescanLibraries(music: true, video: true);
        SettingsAddLibraryFolderButton.Click += (_, _) => AddCustomLibraryFolderAsync();
        SettingsKeybindingsButton.Click += (_, _) => ShowKeybindingsDialog();
    }

    private void RefreshSettingsLibraryFoldersList()
    {
        if (SettingsLibraryFoldersList == null) return;
        string category = SettingsLibraryCategoryComboBox?.SelectedItem is ComboBoxItem cbi && cbi.Tag is string tag
            ? tag
            : "Other";

        var cfg = _configService.Config;
        var folderItems = new List<ShellLibraryFolderItem>();

        if (string.Equals(category, "Music", StringComparison.OrdinalIgnoreCase))
        {
            string sysMusic = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (!string.IsNullOrWhiteSpace(sysMusic) && Directory.Exists(sysMusic))
                folderItems.Add(new ShellLibraryFolderItem { Path = sysMusic, CategoryKey = "Music", IsSystem = true });

            if (cfg.MediaLibraryFolders != null)
            {
                foreach (string f in cfg.MediaLibraryFolders)
                {
                    if (!string.IsNullOrWhiteSpace(f) &&
                        !folderItems.Any(i => string.Equals(i.Path, f, StringComparison.OrdinalIgnoreCase)))
                    {
                        folderItems.Add(new ShellLibraryFolderItem { Path = f, CategoryKey = "Music", IsSystem = false });
                    }
                }
            }
        }
        else
        {
            if (string.Equals(category, "Other", StringComparison.OrdinalIgnoreCase))
            {
                string sysVideos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                if (!string.IsNullOrWhiteSpace(sysVideos) && Directory.Exists(sysVideos))
                    folderItems.Add(new ShellLibraryFolderItem { Path = sysVideos, CategoryKey = "Other", IsSystem = true });

                if ((cfg.VideoCategoryFolders == null ||
                     !cfg.VideoCategoryFolders.TryGetValue("Other", out var otherList) ||
                     otherList.Count == 0) &&
                    cfg.MediaLibraryFolders != null)
                {
                    foreach (string legacy in cfg.MediaLibraryFolders)
                    {
                        if (!string.IsNullOrWhiteSpace(legacy) &&
                            !folderItems.Any(i => string.Equals(i.Path, legacy, StringComparison.OrdinalIgnoreCase)))
                        {
                            folderItems.Add(new ShellLibraryFolderItem { Path = legacy, CategoryKey = "Other", IsSystem = false });
                        }
                    }
                }
            }

            if (cfg.VideoCategoryFolders != null &&
                cfg.VideoCategoryFolders.TryGetValue(category, out var catList) &&
                catList != null)
            {
                foreach (string f in catList)
                {
                    if (!string.IsNullOrWhiteSpace(f) &&
                        !folderItems.Any(i => string.Equals(i.Path, f, StringComparison.OrdinalIgnoreCase)))
                    {
                        folderItems.Add(new ShellLibraryFolderItem { Path = f, CategoryKey = category, IsSystem = false });
                    }
                }
            }
        }

        SettingsLibraryFoldersList.ItemsSource = folderItems;
    }

    private void LoadInlineSettingsState()
    {
        _isLoadingSettingsPage = true;
        try
        {
            var cfg = _configService.Config;
            SelectComboTag(SettingsUiStyleComboBox, string.IsNullOrWhiteSpace(cfg.UiStyle) ? "Windows11" : cfg.UiStyle);
            SelectComboTag(SettingsLanguageComboBox, cfg.Language);
            SelectComboTag(SettingsAccentComboBox, string.IsNullOrWhiteSpace(cfg.AccentColorHex) ? "Win11" : cfg.AccentColorHex);
            SelectComboTag(SettingsThemeComboBox, cfg.Theme is "Light" or "Dark" ? cfg.Theme : "Default");
            SelectComboTag(SettingsResumeComboBox, cfg.ResumeBehavior);

            SettingsSkipIntroBox.Value = cfg.SkipIntroSeconds > 0 ? cfg.SkipIntroSeconds : 85;
            SettingsWebPortBox.Value = cfg.WebRemotePort is >= 1024 and <= 65535 ? cfg.WebRemotePort : 8765;
            SettingsTrayToggle.IsOn = cfg.MinimizeToTray;
            SettingsDiscordToggle.IsOn = cfg.DiscordRichPresence;
            SettingsAmbilightToggle.IsOn = cfg.AmbilightEnabled;
            SettingsCleanShotToggle.IsOn = cfg.CleanScreenshot;
            SettingsCleanTitlesToggle.IsOn = cfg.CleanMediaTitles;
            SettingsAudioPauseToggle.IsOn = cfg.AutoPauseOnAudioDisconnect;
            SettingsBatterySaverToggle.IsOn = cfg.BatterySaverOptimization;
            SettingsGamepadToggle.IsOn = cfg.GamepadEnabled;
            SettingsWebhookToggle.IsOn = cfg.WebhookEnabled;
            SettingsWebhookUrlBox.Text = cfg.WebhookUrl ?? string.Empty;
            SettingsTmdbKeyBox.Text = cfg.TmdbApiKey ?? string.Empty;
            SettingsTranslateEndpointBox.Text = cfg.TranslationEndpoint ?? string.Empty;

            RefreshSettingsLibraryFoldersList();

            long cacheBytes = _thumbnailService.GetCacheSizeBytes();
            SettingsClearCacheButton.Content = $"Clear Cache ({cacheBytes / (1024.0 * 1024.0):F1} MB)";
        }
        finally
        {
            _isLoadingSettingsPage = false;
        }
    }
}
