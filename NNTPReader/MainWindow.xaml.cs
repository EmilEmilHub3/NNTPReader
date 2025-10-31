using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using NNTPReader.Services;

namespace NNTPReader
{
    /// <summary>
    /// The MainWindow is the root WPF window for the NNTP Reader application.
    /// It initializes the ViewModel and connects UI events to ViewModel commands.
    /// 
    /// Responsibilities:
    /// - Instantiate and inject required services (SettingsService, NntpClient)
    /// - Pass the password from the PasswordBox to the ViewModel
    /// - Handle UI interactions such as double-clicking a group
    /// </summary>
    public partial class MainWindow : Window
    {
        /// <summary>
        /// Initializes the main window and sets up dependency injection
        /// between the UI and the MainViewModel.
        /// </summary>
        public MainWindow()
        {
            InitializeComponent();

            // Create real service instances.
            // SettingsService handles persistent storage (e.g., saving server info)
            // NntpClient handles all NNTP network communication.
            var settings = new SettingsService();
            var client = new NntpClient();

            // Inject both services into the ViewModel (Dependency Injection).
            // This makes MainViewModel testable and keeps UI logic separate.
            DataContext = new MainViewModel(settings, client);
        }

        /// <summary>
        /// Event handler for the Connect button click.
        /// Passes the password from the PasswordBox to the ViewModel.
        /// </summary>
        private void OnConnectClicked(object sender, RoutedEventArgs e)
        {
            // Ensure the DataContext is actually the MainViewModel
            if (DataContext is MainViewModel vm)
            {
                // Update ViewModel with the password entered by the user
                vm.Password = PwdBox.Password;
            }
        }

        /// <summary>
        /// Event handler triggered when a user double-clicks a newsgroup in the list.
        /// It automatically opens the selected group and loads its latest headers.
        /// </summary>
        private async void GroupsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // Only execute if a group is currently selected in the ViewModel
            if (DataContext is MainViewModel vm && vm.SelectedGroup != null)
            {
                // Run the "Open Group" command to fetch article range (first/last numbers)
                vm.OpenGroupCommand.Execute(null);

                // Small delay to let the server process before requesting headers
                await Task.Delay(300);

                // Load the headers (XOVER) for the selected group
                vm.LoadHeadersCommand.Execute(null);
            }
        }
    }
}
