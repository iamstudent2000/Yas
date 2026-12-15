using System.Text.RegularExpressions;

namespace YasPortal.Infrastructure.Formatting;

// Turns the message of an ArgumentException into text that can be shown to a person.
public static class ArgumentMessage
{
    // .NET adds an English note such as "(Parameter 'fileName')" to the end of the message; it is removed here.
    // Our own messages are already Persian, so only the note needs to go.
    public static string ForPerson(ArgumentException ex)
    {
        return Regex.Replace(ex.Message, @"\s*\(Parameter '[^']*'\)\s*$", "").Trim();
    }
}
