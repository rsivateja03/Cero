using System.Text;

namespace Cero.Core.Playback;

/// <summary>Splits mpv-style command strings (supports quotes, escapes, and semicolon-chained commands) into argument arrays.</summary>
public static class MpvCommandParser
{
    public static IReadOnlyList<string[]> SplitCommands(string? rawCommand)
    {
        if (string.IsNullOrWhiteSpace(rawCommand))
            return [];

        var commands = new List<string[]>();
        var currentArgs = new List<string>();
        var currentToken = new StringBuilder();
        bool hasToken = false;
        char quote = '\0';

        void FlushToken()
        {
            if (hasToken)
            {
                currentArgs.Add(currentToken.ToString());
                currentToken.Clear();
                hasToken = false;
            }
        }

        void FlushCommand()
        {
            FlushToken();
            if (currentArgs.Count > 0)
            {
                commands.Add([.. currentArgs]);
                currentArgs.Clear();
            }
        }

        string text = rawCommand.Trim();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            if (quote != '\0')
            {
                if (c == '\\' && quote == '"' && i + 1 < text.Length)
                {
                    char next = text[++i];
                    currentToken.Append(next switch
                    {
                        'n' => '\n',
                        't' => '\t',
                        'r' => '\r',
                        _ => next
                    });
                    hasToken = true;
                }
                else if (c == quote)
                {
                    quote = '\0';
                }
                else
                {
                    currentToken.Append(c);
                    hasToken = true;
                }

                continue;
            }

            if (c == '#')
            {
                // Ignore trailing comment once outside quotes.
                if (!hasToken && currentArgs.Count == 0)
                    break;

                if (i > 0 && char.IsWhiteSpace(text[i - 1]))
                    break;
            }

            if (c is '"' or '\'')
            {
                quote = c;
                hasToken = true;
            }
            else if (c == ';')
            {
                FlushCommand();
            }
            else if (char.IsWhiteSpace(c))
            {
                FlushToken();
            }
            else if (c == '\\' && i + 1 < text.Length && (char.IsWhiteSpace(text[i + 1]) || text[i + 1] is '"' or '\'' or ';' or '\\'))
            {
                currentToken.Append(text[++i]);
                hasToken = true;
            }
            else
            {
                currentToken.Append(c);
                hasToken = true;
            }
        }

        FlushCommand();
        return commands;
    }
}

