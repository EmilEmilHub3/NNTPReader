using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NNTPReader.Services
{
    /// <summary>
    /// Abstraction for NNTP communication used by ViewModels and tests.
    /// Supports async operations and proper disposal.
    /// </summary>
    public interface INntpClient : IAsyncDisposable
    {
        Task<string> ConnectAsync(string host, int port, bool useTls);
        Task<string> AuthenticateAsync(string username, string password);
        Task<List<string>> ListGroupsAsync();
        Task<(string resp, int first, int last, string name)> GroupAsync(string group);
        Task<List<string>> XOverAsync(int start, int end);
        Task<string> GetArticleAsync(int number);
        Task<string> PostAsync(string newsgroup, string subject, string from, string body);
    }
}
