using System;
using System.Linq;
using System.Threading.Tasks;
using NNTPReader.Services;
using Xunit;

namespace NNTPReader.Tests
{
    /// <summary>
    /// End-to-end / integration-like tests for the NNTP project.
    /// Each test corresponds to one use case (US1–US9) from the assignment.
    /// IMPORTANT: These tests talk to the real server (news.dotsrc.org) and
    /// require valid credentials.
    /// </summary>
    public class UseStoriesTests
    {
        // --- Test configuration (your own login) ---

        private const string Server = "news.dotsrc.org";
        private const int Port = 119;
        private const bool UseTls = false;

        // My own (Change if needed)
        private const string Username = "emilr8@gmail.com";
        private const string Password = "91fa84";

        /// <summary>
        /// Helper method used by most tests:
        /// 1) create an NNTP client (through the interface)
        /// 2) connect to the server
        /// 3) authenticate
        /// returns a ready-to-use client
        /// </summary>
        private static async Task<INntpClient> ConnectAndLoginAsync()
        {
            // Create the real, networked client
            INntpClient client = new NntpClient();

            // Connect to the server (should return 200 or 201)
            var greet = await client.ConnectAsync(Server, Port, UseTls);
            Assert.StartsWith("20", greet);   // 200 = posting allowed, 201 = no posting

            // Authenticate so the server will allow LIST/GROUP
            var authResp = await client.AuthenticateAsync(Username, Password);

            // Dotsrc typically says 281 (OK) – accept 283 too just in case
            Assert.True(authResp.StartsWith("281") || authResp.StartsWith("283"),
                $"Auth failed: {authResp}");

            return client;
        }

        // --------------------------------------------------------------------
        // US1 – Save server / user / pass so they persist between runs
        // --------------------------------------------------------------------

        [Fact]
        public void US1_CanSaveSettingsToDisk()
        {
            // Arrange: write settings to disk
            var service = new SettingsService();
            service.Settings.Server = Server;
            service.Settings.Port = Port;
            service.Settings.UseTls = UseTls;
            service.Settings.Username = Username;
            service.Settings.Password = Password;

            // Act: save to file (%AppData%\NNTPReader\settings.json)
            service.Save();

            // Assert: load again and verify values
            var service2 = new SettingsService();
            Assert.Equal(Server, service2.Settings.Server);
            Assert.Equal(Port, service2.Settings.Port);
            Assert.Equal(UseTls, service2.Settings.UseTls);
            Assert.Equal(Username, service2.Settings.Username);
            Assert.Equal(Password, service2.Settings.Password);
        }

        // --------------------------------------------------------------------
        // US2 – List all available newsgroups from the server
        // --------------------------------------------------------------------

        [Fact]
        public async Task US2_CanListGroups()
        {
            // Arrange: connect + login
            await using var client = await ConnectAndLoginAsync();

            // Act: ask server for all groups
            var groups = await client.ListGroupsAsync();

            // Assert: we actually got something back
            Assert.NotEmpty(groups);
            // And we can find at least one Danish group
            Assert.Contains(groups, g => g.StartsWith("dk.", StringComparison.OrdinalIgnoreCase));
        }

        // --------------------------------------------------------------------
        // US3 – Select a specific group (dk.test)
        // --------------------------------------------------------------------

        [Fact]
        public async Task US3_CanSelectTestGroup()
        {
            // Arrange
            await using var client = await ConnectAndLoginAsync();

            // Act: select dk.test
            var (resp, first, last, name) = await client.GroupAsync("dk.test");

            // Assert: server responded with 211 n f l s
            Assert.StartsWith("211", resp);
            Assert.Equal("dk.test", name);
            // Sanity check: article range must make sense
            Assert.True(last >= first);
        }

        // --------------------------------------------------------------------
        // US4 – Read latest article(s) from dk.test
        // --------------------------------------------------------------------

        [Fact]
        public async Task US4_CanReadArticleFromTestGroup()
        {
            // Arrange
            await using var client = await ConnectAndLoginAsync();

            // First open the group so we know first/last article numbers
            var (_, first, last, _) = await client.GroupAsync("dk.test");

            // Act: request the last 10 articles (or fewer if group is small)
            int start = Math.Max(first, last - 9);
            var headers = await client.XOverAsync(start, last);

            // There should be at least one header
            Assert.NotEmpty(headers);

            // Take the newest article (last line in XOVER)
            var lastLine = headers[^1];
            var parts = lastLine.Split('\t');
            int articleNumber = int.Parse(parts[0]);

            // Now fetch the article body
            var article = await client.GetArticleAsync(articleNumber);

            // Assert: we got some content
            Assert.False(string.IsNullOrWhiteSpace(article));
            // Typical NNTP article has "Path:" header
            Assert.Contains("Path:", article);
        }

        // --------------------------------------------------------------------
        // US5 – Ensure we can select dk.test before posting
        // --------------------------------------------------------------------

        [Fact]
        public async Task US5_CanSelectTestGroupBeforePosting()
        {
            // Arrange
            await using var client = await ConnectAndLoginAsync();

            // Act: open the group
            var (resp, _, _, name) = await client.GroupAsync("dk.test");

            // Assert: correct response and correct group name
            Assert.StartsWith("211", resp);
            Assert.Equal("dk.test", name);
        }

        // --------------------------------------------------------------------
        // US6 – Post to dk.test
        // --------------------------------------------------------------------

        [Fact]
        public async Task US6_CanPostArticleToTestGroup()
        {
            // Arrange
            await using var client = await ConnectAndLoginAsync();

            // Must be in the group before posting
            await client.GroupAsync("dk.test");

            // Act: try to post a harmless test message
            string subject = "School test post " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            string body = "This is a harmless test message for dk.test.\r\nPlease ignore.\r\n";

            var resp = await client.PostAsync("dk.test", subject, "student@example.com", body);

            // Assert:
            // 240 = posted OK
            // 440 = posting not permitted (still OK for the exercise)
            Assert.True(resp.StartsWith("240") || resp.StartsWith("440"),
                $"Unexpected NNTP response: {resp}");
        }

        // --------------------------------------------------------------------
        // US7 – Save favorite groups
        // --------------------------------------------------------------------

        [Fact]
        public void US7_CanSaveFavoriteGroups()
        {
            // Arrange: write favorites to settings
            var service = new SettingsService();
            service.Settings.FavoriteGroups.Clear();
            service.Settings.FavoriteGroups.Add("dk.test");
            service.Settings.FavoriteGroups.Add("dk.teknologi");
            service.Save();

            // Act: load again
            var service2 = new SettingsService();

            // Assert: favorites are persisted
            Assert.Contains("dk.test", service2.Settings.FavoriteGroups);
            Assert.Contains("dk.teknologi", service2.Settings.FavoriteGroups);
        }

        // --------------------------------------------------------------------
        // US8 – Add favorite if not present
        // --------------------------------------------------------------------

        [Fact]
        public void US8_CanAddFavoriteGroup()
        {
            // Arrange
            var service = new SettingsService();
            string newFav = "dk.test";

            // Act: simulate "Add favorite" button from the UI
            if (!service.Settings.FavoriteGroups.Contains(newFav))
            {
                service.Settings.FavoriteGroups.Add(newFav);
                service.Save();
            }

            // Assert: the favorite is now stored
            var service2 = new SettingsService();
            Assert.Contains(newFav, service2.Settings.FavoriteGroups);
        }

        // --------------------------------------------------------------------
        // US9 – Search groups by substring
        // --------------------------------------------------------------------

        [Fact]
        public async Task US9_CanSearchGroupsBySubstring()
        {
            // Arrange
            await using var client = await ConnectAndLoginAsync();

            // Act: get all groups from server
            var groups = await client.ListGroupsAsync();

            // Take only the names (first token in the line)
            var names = groups.Select(l => l.Split(' ')[0]).ToList();

            // Simulate ViewModel search for "dk."
            var result = names
                .Where(g => g.IndexOf("dk.", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            // Assert: we found something, and everything contains "dk."
            Assert.NotEmpty(result);
            Assert.All(result, g => Assert.Contains("dk.", g, StringComparison.OrdinalIgnoreCase));
        }
    }
}
