using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace NNTPReader.Services
{
    /// <summary>
    /// Very small NNTP client that talks directly to an NNTP server over TCP (optionally TLS).
    /// Handles basic commands: CONNECT, AUTH, LIST, GROUP, XOVER, ARTICLE, POST, QUIT.
    /// </summary>
    public sealed class NntpClient : INntpClient


    {
        private TcpClient? _tcp;
        private StreamReader? _reader;
        private StreamWriter? _writer;

        /// <summary>
        /// Connects to the NNTP server and initializes the read/write streams.
        /// Returns the server greeting line (usually 200 or 201).
        /// </summary>
        /// <param name="host">NNTP server hostname.</param>
        /// <param name="port">NNTP port (119 for plain, 563 for TLS).</param>
        /// <param name="useTls">If true, wraps network stream in SSL/TLS.</param>
        public async Task<string> ConnectAsync(string host, int port, bool useTls)
        {
            _tcp = new TcpClient();
            await _tcp.ConnectAsync(host, port);

            var netStream = _tcp.GetStream();
            Stream stream = netStream;

            // If TLS is requested, upgrade the connection.
            if (useTls)
            {
                var ssl = new SslStream(netStream, leaveInnerStreamOpen: false);
                await ssl.AuthenticateAsClientAsync(host);
                stream = ssl;
            }

            // Reader/writer use ASCII because NNTP is a text-based protocol.
            _reader = new StreamReader(stream, Encoding.ASCII, false, 8192, false);
            _writer = new StreamWriter(stream, Encoding.ASCII, 8192, false)
            {
                NewLine = "\r\n",
                AutoFlush = true
            };

            // First line from the server is the greeting (e.g. "200 ...").
            var greeting = await ReadLineAsync();
            return greeting;
        }

        /// <summary>
        /// Authenticates with the server using AUTHINFO USER/PASS if required.
        /// </summary>
        /// <param name="username">NNTP username.</param>
        /// <param name="password">NNTP password.</param>
        /// <returns>Server response string (expected: 281).</returns>
        public async Task<string> AuthenticateAsync(string username, string password)
        {
            await SendLineAsync($"AUTHINFO USER {username}");
            var response = await ReadLineAsync();

            // 381 means: "Need password"
            if (response.StartsWith("381", StringComparison.Ordinal))
            {
                await SendLineAsync($"AUTHINFO PASS {password}");
                response = await ReadLineAsync();
            }

            return response;
        }

        /// <summary>
        /// Requests a full list of groups from the server (LIST).
        /// </summary>
        /// <returns>All lines returned by the server after LIST.</returns>
        /// <exception cref="IOException">Thrown if server does not return 215.</exception>
        public async Task<List<string>> ListGroupsAsync()
        {
            await SendLineAsync("LIST");
            var first = await ReadLineAsync();

            if (!first.StartsWith("215", StringComparison.Ordinal))
                throw new IOException($"LIST failed: {first}");

            // After 215 the server sends a multiline list, ending with a single dot.
            return await ReadMultilineAsync();
        }

        /// <summary>
        /// Selects a group using GROUP &lt;name&gt; and parses basic group info.
        /// </summary>
        /// <param name="group">The group name to select.</param>
        /// <returns>
        /// A tuple: 
        /// resp = full server line, 
        /// first = first article number, 
        /// last = last article number, 
        /// name = the group name the server confirmed.
        /// </returns>
        public async Task<(string resp, int first, int last, string name)> GroupAsync(string group)
        {
            await SendLineAsync($"GROUP {group}");
            var line = await ReadLineAsync(); // 211 n f l s
            if (!line.StartsWith("211", StringComparison.Ordinal))
                throw new IOException($"GROUP failed: {line}");

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int first = int.Parse(parts[2]);
            int last = int.Parse(parts[3]);
            string name = parts[4];
            return (line, first, last, name);
        }

        /// <summary>
        /// Requests an overview (XOVER) for a given article range.
        /// This is used to build the list of headers in the UI.
        /// </summary>
        /// <param name="start">First article number.</param>
        /// <param name="end">Last article number.</param>
        /// <returns>List of XOVER lines (tab-separated fields).</returns>
        public async Task<List<string>> XOverAsync(int start, int end)
        {
            await SendLineAsync($"XOVER {start}-{end}");
            var first = await ReadLineAsync();
            if (!first.StartsWith("224", StringComparison.Ordinal))
                throw new IOException($"XOVER failed: {first}");

            return await ReadMultilineAsync();
        }

        /// <summary>
        /// Downloads a full article (headers + body) by article number.
        /// </summary>
        /// <param name="number">Article number in the current group.</param>
        /// <returns>Full article text joined with CRLF.</returns>
        public async Task<string> GetArticleAsync(int number)
        {
            await SendLineAsync($"ARTICLE {number}");
            var first = await ReadLineAsync();
            if (!first.StartsWith("220", StringComparison.Ordinal))
                throw new IOException($"ARTICLE failed: {first}");

            var lines = await ReadMultilineAsync();
            return string.Join("\r\n", lines);
        }

        /// <summary>
        /// Posts a new article to the server (POST command).
        /// </summary>
        /// <param name="newsgroup">Target newsgroup.</param>
        /// <param name="subject">Article subject.</param>
        /// <param name="from">From header value.</param>
        /// <param name="body">Article body (plain text).</param>
        /// <returns>Final server response (expected: 240).</returns>
        public async Task<string> PostAsync(string newsgroup, string subject, string from, string body)
        {
            await SendLineAsync("POST");
            var resp = await ReadLineAsync();
            if (!resp.StartsWith("340", StringComparison.Ordinal))
                return resp; // Posting not allowed, or server refused.

            // Minimal NNTP headers:
            await SendLineAsync($"From: {from}");
            await SendLineAsync($"Newsgroups: {newsgroup}");
            await SendLineAsync($"Subject: {subject}");
            await SendLineAsync("Content-Type: text/plain; charset=us-ascii");
            await SendLineAsync(string.Empty); // Blank line = end of headers

            // Send body line by line, dot-stuffing when needed.
            using (var sr = new StringReader(body))
            {
                string? line;
                while ((line = sr.ReadLine()) != null)
                {
                    // RFC: lines starting with '.' must be prefixed with another '.'
                    if (line.StartsWith('.')) line = "." + line;
                    await SendLineAsync(line);
                }
            }

            // Single dot marks end of article.
            await SendLineAsync(".");
            var final = await ReadLineAsync();
            return final;
        }

        // -----------------------
        // Helper methods
        // -----------------------

        /// <summary>
        /// Sends one line to the server, adding CRLF.
        /// </summary>
        private async Task SendLineAsync(string line)
        {
            if (_writer == null)
                throw new IOException("Not connected to NNTP server.");
            await _writer.WriteLineAsync(line);
        }

        /// <summary>
        /// Reads one line from the server.
        /// </summary>
        private async Task<string> ReadLineAsync()
        {
            if (_reader == null)
                throw new IOException("Not connected to NNTP server.");
            var s = await _reader.ReadLineAsync();
            return s ?? string.Empty;
        }

        /// <summary>
        /// Reads a multiline NNTP response until a single dot line is received.
        /// Takes care of un-dot-stuffing.
        /// </summary>
        private async Task<List<string>> ReadMultilineAsync()
        {
            var list = new List<string>();
            while (true)
            {
                var line = await ReadLineAsync();
                if (line == ".")
                    break;

                // Lines starting with ".." are dot-stuffed, remove one dot.
                if (line.StartsWith("..", StringComparison.Ordinal))
                    line = line.Substring(1);

                list.Add(line);
            }
            return list;
        }

        /// <summary>
        /// Sends QUIT (if possible) and disposes the underlying resources.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            try
            {
                if (_writer != null)
                    await _writer.WriteLineAsync("QUIT");
            }
            catch
            {
                // Ignore errors during shutdown.
            }

            _writer?.Dispose();
            _reader?.Dispose();
            _tcp?.Close();
        }
    }
}
