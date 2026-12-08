using System.Net;
using System.Text.RegularExpressions;
using YasPortal.Domain.PhoneBook;

namespace YasPortal.Domain.Guides;

/// <summary>
/// The search rule for guides, shared by the reader page and the admin list: a guide matches when every word the person typed
/// is found in its title, its short summary, its group name or the text of the guide itself. Persian and Arabic digits and letters count as the same
/// (the same reading rules as the phone book). An empty search matches every guide.
/// </summary>
public static class GuideSearch
{
    // Anything between < and > in the stored page (the tags and their settings).
    private static readonly Regex Tags = new("<[^>]*>", RegexOptions.Compiled);

    /// <summary>
    /// The readable words of a guide's stored page: the tags are removed (each one leaves a space, so words in different paragraphs stay apart)
    /// and codes such as &amp;nbsp; become the characters they stand for. Used so a search finds words inside the guide text.
    /// </summary>
    public static string PlainText(string? html) =>
        string.IsNullOrEmpty(html) ? "" : WebUtility.HtmlDecode(Tags.Replace(html, " "));

    /// <summary>
    /// True when every typed word is found in the title, summary, group name or body text. <paramref name="bodyText"/> is the guide's text
    /// already turned into plain words with <see cref="PlainText"/> (empty when the list did not load the text).
    /// </summary>
    public static bool Matches(string? title, string? summary, string? groupName, string? query, string? bodyText = null) =>
        string.IsNullOrWhiteSpace(query)
        || PhoneBookText.ContainsAllWords(string.Join(' ', new[] { title, summary, groupName, bodyText }.Where(x => !string.IsNullOrEmpty(x))), query);
}
