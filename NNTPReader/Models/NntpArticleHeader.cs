using System;

namespace NNTPReader.Models
{
    /// <summary>
    /// Represents a single NNTP article header (overview entry) returned from XOVER.
    /// </summary>
    public class NntpArticleHeader
    {
        /// <summary>
        /// Article number inside the selected newsgroup.
        /// </summary>
        public int Number { get; set; }

        /// <summary>
        /// Subject/title of the article.
        /// </summary>
        public string Subject { get; set; } = string.Empty;

        /// <summary>
        /// Sender information (usually "Name &lt;email@host&gt;").
        /// </summary>
        public string From { get; set; } = string.Empty;

        /// <summary>
        /// Raw date string as returned by the NNTP server.
        /// </summary>
        public string Date { get; set; } = string.Empty;

        /// <summary>
        /// Globally unique message identifier for the article.
        /// </summary>
        public string MessageId { get; set; } = string.Empty;
    }
}
