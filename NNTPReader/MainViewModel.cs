using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;
using NNTPReader.Models;
using NNTPReader.Services;

namespace NNTPReader
{
    /// <summary>
    /// ViewModel for the main window.
    /// Acts as the "bridge" between the WPF UI and the NNTP/network and settings services.
    /// Exposes bindable properties (Server, Port, Groups, Headers, ArticleText, etc.)
    /// and commands (Connect, LoadGroups, OpenGroup, Post...).
    /// Uses constructor injection so it is testable.
    /// </summary>
    public sealed class MainViewModel : INotifyPropertyChanged
    {
        // Services injected from the outside (UI creates them)
        private readonly SettingsService _settings;
        private readonly NntpClient _client;

        // --------------------------------------------------------------------
        // Settings-bound properties (what the user types in the top bar)
        // --------------------------------------------------------------------

        /// <summary>
        /// NNTP server hostname, persisted in settings.
        /// </summary>
        public string Server
        {
            get => _settings.Settings.Server;
            set { _settings.Settings.Server = value; OnPropertyChanged(); }
        }

        /// <summary>
        /// NNTP port, typically 119 or 563.
        /// </summary>
        public int Port
        {
            get => _settings.Settings.Port;
            set { _settings.Settings.Port = value; OnPropertyChanged(); }
        }

        /// <summary>
        /// Whether to use TLS when connecting.
        /// </summary>
        public bool UseTls
        {
            get => _settings.Settings.UseTls;
            set { _settings.Settings.UseTls = value; OnPropertyChanged(); }
        }

        /// <summary>
        /// Username for authentication against the NNTP server.
        /// </summary>
        public string Username
        {
            get => _settings.Settings.Username;
            set { _settings.Settings.Username = value; OnPropertyChanged(); }
        }

        /// <summary>
        /// Password for authentication. Is set from the UI (code-behind) before connect.
        /// </summary>
        public string Password
        {
            get => _settings.Settings.Password;
            set { _settings.Settings.Password = value; OnPropertyChanged(); }
        }

        // --------------------------------------------------------------------
        // Status + group info
        // --------------------------------------------------------------------

        private string _status = "Not connected";

        /// <summary>
        /// Current status text shown in the UI (e.g. "Connecting...", "Loaded 120 groups", errors, etc.)
        /// </summary>
        public string Status
        {
            get => _status;
            private set { _status = value; OnPropertyChanged(); }
        }

        private string _groupInfo = string.Empty;

        /// <summary>
        /// Holds the raw GROUP response like "211 21500 3000 24500 dk.teknologi".
        /// Shown under the status bar so the user can see which group is open.
        /// </summary>
        public string GroupInfo
        {
            get => _groupInfo;
            private set { _groupInfo = value; OnPropertyChanged(); }
        }

        // --------------------------------------------------------------------
        // Collections bound to the UI
        // --------------------------------------------------------------------

        /// <summary>
        /// List of groups currently shown in the Groups ListBox.
        /// Can be "all groups" or "favorites" or "filtered".
        /// </summary>
        public ObservableCollection<string> Groups { get; } = new();

        // cache that holds *all* groups from the server so we can filter locally
        private ObservableCollection<string> _allGroupsCache = new();

        private string _groupSearch = string.Empty;

        /// <summary>
        /// Text the user typed in the search box for filtering groups.
        /// </summary>
        public string GroupSearch
        {
            get => _groupSearch;
            set { _groupSearch = value; OnPropertyChanged(); }
        }

        private string? _selectedGroup;

        /// <summary>
        /// The group the user selected in the UI.
        /// </summary>
        public string? SelectedGroup
        {
            get => _selectedGroup;
            set { _selectedGroup = value; OnPropertyChanged(); }
        }

        /// <summary>
        /// Headers for the currently opened group (shown in the ListView).
        /// </summary>
        public ObservableCollection<NntpArticleHeader> Headers { get; } = new();

        private NntpArticleHeader? _selectedHeader;

        /// <summary>
        /// The currently selected article header; selecting one triggers loading the full article.
        /// </summary>
        public NntpArticleHeader? SelectedHeader
        {
            get => _selectedHeader;
            set
            {
                _selectedHeader = value;
                OnPropertyChanged();
                // fire-and-forget: load the full article text when user selects a header
                _ = LoadArticleAsync();
            }
        }

        private int _headerCount = 50;

        /// <summary>
        /// How many recent headers to load (e.g. "show latest 50").
        /// </summary>
        public int HeaderCount
        {
            get => _headerCount;
            set { _headerCount = value; OnPropertyChanged(); }
        }

        private string _articleText = string.Empty;

        /// <summary>
        /// Full article body shown in the "Article" textbox.
        /// </summary>
        public string ArticleText
        {
            get => _articleText;
            set { _articleText = value; OnPropertyChanged(); }
        }

        private string _composeSubject = string.Empty;

        /// <summary>
        /// Subject for the article the user is composing.
        /// </summary>
        public string ComposeSubject
        {
            get => _composeSubject;
            set { _composeSubject = value; OnPropertyChanged(); }
        }

        private string _composeBody = string.Empty;

        /// <summary>
        /// Body for the article the user is composing.
        /// </summary>
        public string ComposeBody
        {
            get => _composeBody;
            set { _composeBody = value; OnPropertyChanged(); }
        }

        // --------------------------------------------------------------------
        // Commands
        // --------------------------------------------------------------------

        public ICommand ConnectCommand { get; }
        public ICommand SaveSettingsCommand { get; }
        public ICommand LoadGroupsCommand { get; }
        public ICommand LoadFavoriteGroupsCommand { get; }
        public ICommand AddFavoriteGroupCommand { get; }
        public ICommand SearchGroupsCommand { get; }
        public ICommand OpenGroupCommand { get; }
        public ICommand LoadHeadersCommand { get; }
        public ICommand PostArticleCommand { get; }

        // --------------------------------------------------------------------
        // Constructor (with DI)
        // --------------------------------------------------------------------

        /// <summary>
        /// Creates the ViewModel and wires up commands.
        /// The actual services are injected from the outside (from MainWindow),
        /// which makes this ViewModel testable.
        /// </summary>
        /// <param name="settings">Service for loading/saving app settings.</param>
        /// <param name="client">Service for NNTP communication.</param>
        public MainViewModel(SettingsService settings, NntpClient client)
        {
            _settings = settings;
            _client = client;

            // Wire up commands to methods
            ConnectCommand = new RelayCommand(async () => await ConnectAsync());
            SaveSettingsCommand = new RelayCommand(() => _settings.Save());
            LoadGroupsCommand = new RelayCommand(async () => await LoadGroupsAsync());
            LoadFavoriteGroupsCommand = new RelayCommand(LoadFavoritesToList);
            AddFavoriteGroupCommand = new RelayCommand(AddFavorite);
            SearchGroupsCommand = new RelayCommand(SearchGroups);
            OpenGroupCommand = new RelayCommand(async () => await OpenGroupAsync());
            LoadHeadersCommand = new RelayCommand(async () => await LoadHeadersAsync());
            PostArticleCommand = new RelayCommand(async () => await PostAsync());
        }

        // --------------------------------------------------------------------
        // Core logic
        // --------------------------------------------------------------------

        /// <summary>
        /// Connects to the NNTP server, authenticates, and immediately loads groups.
        /// Called from the Connect button.
        /// </summary>
        private async Task ConnectAsync()
        {
            try
            {
                // clear previous group info
                GroupInfo = string.Empty;
                Status = "Connecting...";

                // connect to server
                var greet = await _client.ConnectAsync(Server, Port, UseTls);
                Status = greet;

                // authenticate if username is provided
                if (!string.IsNullOrWhiteSpace(Username))
                {
                    var auth = await _client.AuthenticateAsync(Username, Password);
                    Status = auth;
                }

                // after connect, load all groups so the user can browse
                Status = "Loading groups...";
                await LoadGroupsAsync();
            }
            catch (Exception ex)
            {
                Status = "Error: " + ex.Message;
            }
        }

        /// <summary>
        /// Loads all groups from the server and fills both the cache and the UI list.
        /// </summary>
        private async Task LoadGroupsAsync()
        {
            try
            {
                Status = "Loading groups...";

                // LIST
                var lines = await _client.ListGroupsAsync();

                // take only the group name (first token)
                _allGroupsCache = new ObservableCollection<string>(
                    lines.Select(l => l.Split(' ')[0]));

                // refresh the visible collection
                Groups.Clear();
                foreach (var g in _allGroupsCache)
                    Groups.Add(g);

                Status = $"Loaded {Groups.Count} groups";
            }
            catch (Exception ex)
            {
                Status = "Error: " + ex.Message;
            }
        }

        /// <summary>
        /// Replaces the group list with the list of favorites stored in settings.
        /// </summary>
        private void LoadFavoritesToList()
        {
            Groups.Clear();
            foreach (var g in _settings.Settings.FavoriteGroups)
                Groups.Add(g);

            Status = $"Favorites: {Groups.Count}";
        }

        /// <summary>
        /// Adds the currently selected group to favorites if not already present.
        /// </summary>
        private void AddFavorite()
        {
            if (!string.IsNullOrWhiteSpace(SelectedGroup) &&
                !_settings.Settings.FavoriteGroups.Contains(SelectedGroup))
            {
                _settings.Settings.FavoriteGroups.Add(SelectedGroup);
                _settings.Save();
            }
        }

        /// <summary>
        /// Filters the group list using the text the user typed.
        /// Works on the cached list that came from the server.
        /// </summary>
        private void SearchGroups()
        {
            if (_allGroupsCache.Count == 0)
            {
                Status = "Load groups first";
                return;
            }

            var text = GroupSearch ?? string.Empty;
            var filtered = _allGroupsCache
                .Where(g => g.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            Groups.Clear();
            foreach (var g in filtered)
                Groups.Add(g);

            Status = $"Found {Groups.Count} groups";
        }

        private int _groupFirst, _groupLast;

        /// <summary>
        /// Opens the currently selected group on the NNTP server (GROUP command)
        /// and stores the first/last article numbers so we can load headers.
        /// </summary>
        private async Task OpenGroupAsync()
        {
            if (string.IsNullOrWhiteSpace(SelectedGroup))
                return;

            try
            {
                var result = await _client.GroupAsync(SelectedGroup);
                _groupFirst = result.first;
                _groupLast = result.last;

                // show raw server response
                Status = result.resp;
                GroupInfo = result.resp;
            }
            catch (Exception ex)
            {
                Status = "Error: " + ex.Message;
            }
        }

        /// <summary>
        /// Loads the latest headers (XOVER) from the currently opened group.
        /// If the group isn't opened yet, it opens it first.
        /// </summary>
        private async Task LoadHeadersAsync()
        {
            if (string.IsNullOrWhiteSpace(SelectedGroup))
                return;

            try
            {
                // if we haven't done GROUP yet, do it now
                if (_groupLast == 0)
                    await OpenGroupAsync();

                // calculate range (last N articles)
                var start = Math.Max(_groupFirst, _groupLast - HeaderCount + 1);

                // fetch XOVER
                var lines = await _client.XOverAsync(start, _groupLast);

                Headers.Clear();
                foreach (var l in lines)
                {
                    var parts = l.Split('\t');
                    if (parts.Length < 5) continue;
                    if (!int.TryParse(parts[0], out var n)) continue;

                    Headers.Add(new NntpArticleHeader
                    {
                        Number = n,
                        Subject = parts[1],
                        From = parts[2],
                        Date = parts[3],
                        MessageId = parts[4]
                    });
                }

                Status = $"Loaded {Headers.Count} headers";
            }
            catch (Exception ex)
            {
                Status = "Error: " + ex.Message;
            }
        }

        /// <summary>
        /// Loads the full article body when a header is selected.
        /// </summary>
        private async Task LoadArticleAsync()
        {
            if (SelectedHeader == null)
                return;

            try
            {
                ArticleText = await _client.GetArticleAsync(SelectedHeader.Number);
            }
            catch (Exception ex)
            {
                Status = "Error: " + ex.Message;
            }
        }

        /// <summary>
        /// Posts a new article to the currently selected group.
        /// Uses the ComposeSubject and ComposeBody from the UI.
        /// </summary>
        private async Task PostAsync()
        {
            if (string.IsNullOrWhiteSpace(SelectedGroup))
                return;

            try
            {
                var from = string.IsNullOrWhiteSpace(Username)
                    ? "student@example.com"
                    : Username;

                var resp = await _client.PostAsync(SelectedGroup, ComposeSubject, from, ComposeBody);

                Status = resp;
                // clear fields after posting
                ComposeSubject = string.Empty;
                ComposeBody = string.Empty;
            }
            catch (Exception ex)
            {
                Status = "Error: " + ex.Message;
            }
        }

        // --------------------------------------------------------------------
        // INotifyPropertyChanged
        // --------------------------------------------------------------------

        /// <summary>
        /// Raised whenever a bindable property changes.
        /// </summary>
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>
        /// Helper to notify the UI that a property value has changed.
        /// </summary>
        private void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
