using System.Text;
using System.Text.RegularExpressions;

namespace MatTransform.Tests.Structure;

/// <summary>A string in C#. In <see cref="Value"/> a star stands for every hole of <c>$"…"</c>; what is in the holes is code of its own.</summary>
internal sealed record Literal(int Start, int End, string Value, IReadOnlyList<(int Start, int End)> Holes);

/// <summary>Just enough of C# to tell code, comments and strings apart, and to read the arguments of a call.</summary>
internal static class CSharp
{
    /// <summary>All strings, also those in the holes of others.</summary>
    public static IEnumerable<Literal> Strings(string code, int from, int to)
    {
        foreach (var text in Steps(code, from, to).Select(step => step.Text).OfType<Literal>())
        {
            yield return text;
            foreach (var inner in text.Holes.SelectMany(hole => Strings(code, hole.Start, hole.End)))
            {
                yield return inner;
            }
        }
    }

    public static IEnumerable<(int Start, int End)> Comments(string code) => Steps(code, 0, code.Length).Where(step => step.Comment).Select(step => (step.Start, step.End));

    /// <summary>The code with spaces instead of its comments. Everything stays in its place.</summary>
    public static string WithoutComments(string code) => Blank(code, Comments(code));

    public static string Blank(string text, IEnumerable<(int Start, int End)> places)
    {
        var left = new StringBuilder(text);
        foreach (var (start, end) in places)
        {
            for (var i = start; i < end; i++)
            {
                left[i] = left[i] == '\n' ? '\n' : ' ';
            }
        }

        return left.ToString();
    }

    /// <summary>The arguments of a call, a list or an index whose bracket opens here.</summary>
    public static IReadOnlyList<(int Start, int End)> Arguments(string code, int open)
    {
        var close = Close(code, open);
        var arguments = new List<(int, int)>();
        var start = open + 1;
        foreach (var comma in Marks(code, open + 1, close).Where(mark => code[mark] == ','))
        {
            arguments.Add((start, comma));
            start = comma + 1;
        }

        if (!string.IsNullOrWhiteSpace(code[start..close]))
        {
            arguments.Add((start, close));
        }

        return arguments;
    }

    /// <summary>The bracket that belongs to the one that opens here.</summary>
    public static int Close(string code, int open)
    {
        var depth = 0;
        foreach (var step in Steps(code, open, code.Length).Where(step => step.IsCode))
        {
            depth += code[step.Start] is '(' or '[' or '{' ? 1 : code[step.Start] is ')' or ']' or '}' ? -1 : 0;
            if (depth == 0)
            {
                return step.Start;
            }
        }

        throw new InvalidOperationException("A bracket is not closed: " + code[open..Math.Min(code.Length, open + 60)]);
    }

    /// <summary>
    /// What an expression that makes a string can come to: both sides of <c>?:</c>, the arms of a <c>switch</c>, sums put together, and a star for what only the running program
    /// knows.
    /// </summary>
    /// <param name="follow">So many times a name is followed to where its value comes from. A name that is not followed is a star.</param>
    public static IReadOnlyList<string> Values(string code, int start, int end, int follow = 0)
    {
        while (start < end && char.IsWhiteSpace(code[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(code[end - 1]))
        {
            end--;
        }

        if (start < end && code[start] == '(' && Close(code, start) == end - 1)
        {
            return Values(code, start + 1, end - 1, follow);
        }

        // not the question marks of ?. and ?[ and ??
        var marks = Marks(code, start, end).Where(mark => code[mark] != '?' || (code[mark + 1] is not ('?' or '.' or '[') && code[mark - 1] != '?')).ToList();
        if (marks.FindIndex(mark => code[mark] == '?') is >= 0 and var question)
        {
            var open = 0;
            var colon = marks.Skip(question).First(mark => (open += code[mark] == '?' ? 1 : code[mark] == ':' ? -1 : 0) == 0);
            return [.. Values(code, marks[question] + 1, colon, follow), .. Values(code, colon + 1, end, follow)];
        }

        if (code.AsSpan(start, end - start).IndexOf(" switch") is >= 0 and var arms && code.IndexOf('{', start + arms) is > 0 and var brace && brace < end && Close(code, brace) == end - 1)
        {
            return [.. Arguments(code, brace).SelectMany(arm => Values(code, code.IndexOf("=>", arm.Start, StringComparison.Ordinal) + 2, arm.End, follow))];
        }

        if (marks.Where(mark => code[mark] == '+').ToList() is { Count: > 0 } sums)
        {
            IReadOnlyList<string> all = [""];
            var part = start;
            foreach (var next in sums.Append(end))
            {
                var values = Values(code, part, next, follow);
                all = [.. all.SelectMany(first => values.Select(value => first + value))];
                part = next + 1;
            }

            return all;
        }

        var name = code[start..end];
        return Steps(code, start, end).FirstOrDefault().Text is { } text && text.End == end ? [text.Value]
            : name == "null" ? []
            : follow > 0 && name.All(char.IsAsciiLetterOrDigit) ? Origins(code, start, name, follow - 1)
            : ["*"];
    }

    /// <summary>What a name stands for at this place: what was assigned to it, or what the calls of its method hand over.</summary>
    private static IReadOnlyList<string> Origins(string code, int at, string name, int follow)
    {
        var assigned = Regex.Matches(code, $@"\bvar {name} = ").LastOrDefault(match => match.Index < at);
        var method = Regex.Matches(code, $@"\b(\w+)\((?=([^()]*)\bstring {name}\b)").LastOrDefault(match => match.Index < at);
        if (assigned is not null && assigned.Index > (method?.Index ?? -1))
        {
            var start = assigned.Index + assigned.Length;
            return Values(code, start, Marks(code, start, code.Length).First(mark => code[mark] == ';'), follow);
        }

        if (method is null)
        {
            return ["*"];
        }

        var place = method.Groups[2].Value.Count(sign => sign == ',');
        return [.. Regex.Matches(code, $@"\b{method.Groups[1].Value}\(").Where(call => call.Index != method.Index).Select(call => Arguments(code, call.Index + call.Length - 1))
            .Where(arguments => arguments.Count > place).SelectMany(arguments => Values(code, arguments[place].Start, arguments[place].End, follow)).Distinct()];
    }

    /// <summary>The commas, question marks, colons, plus signs and semicolons that stand in no bracket and in no string, up to the bracket that closes all of it.</summary>
    private static IEnumerable<int> Marks(string code, int from, int to)
    {
        var depth = 0;
        foreach (var step in Steps(code, from, to).Where(step => step.IsCode))
        {
            var sign = code[step.Start];
            if (depth == 0 && (sign is ',' or '?' or ':' or '+' or ';' or ')' or ']' or '}'))
            {
                yield return step.Start;
            }

            depth += sign is '(' or '[' or '{' ? 1 : sign is ')' or ']' or '}' ? -1 : 0;
            if (depth < 0)
            {
                yield break;
            }
        }
    }

    /// <summary>Goes through the code. Every step is a comment, a string or one character.</summary>
    private static IEnumerable<Step> Steps(string code, int from, int to)
    {
        for (var at = from; at < to;)
        {
            var text = code[at] is '"' or '$' or '@' ? StringAt(code, at) : null;
            var comment = text is null ? CommentEnd(code, at) : null;
            var end = text?.End ?? comment ?? (code[at] == '\'' ? code.IndexOf('\'', at + (code[at + 1] == '\\' ? 3 : 2)) + 1 : at + 1);
            yield return new Step(at, end, text, comment is not null);
            at = end;
        }
    }

    private static int? CommentEnd(string code, int at)
    {
        if (code[at] != '/' || at + 1 == code.Length || code[at + 1] is not ('/' or '*'))
        {
            return null;
        }

        var end = code[at + 1] == '/' ? code.IndexOf('\n', at) : code.IndexOf("*/", at + 2, StringComparison.Ordinal) + 2;
        return end < 2 ? code.Length : end;
    }

    /// <summary>The string that begins here, if one does: plain, <c>@</c>, <c>$</c> or <c>"""</c>.</summary>
    private static Literal? StringAt(string code, int at)
    {
        var quote = at;
        while (quote < code.Length && (code[quote] is '$' or '@'))
        {
            quote++;
        }

        if (quote >= code.Length || code[quote] != '"')
        {
            return null;
        }

        var dollars = code.AsSpan(at, quote - at).Count('$');
        var verbatim = code.AsSpan(at, quote - at).Contains('@');
        var quotes = verbatim ? 1 : Run(code, quote, '"');
        if (quotes == 2)
        {
            return new Literal(at, quote + 2, "", []);
        }

        var raw = quotes > 2;
        var braces = raw ? dollars : 1;
        var value = new StringBuilder();
        var holes = new List<(int, int)>();
        for (var i = quote + quotes; ; i++)
        {
            if (code[i] == '"' && (!raw || Run(code, i, '"') >= quotes))
            {
                if (!verbatim || code[i + 1] != '"')
                {
                    return new Literal(at, i + quotes, value.ToString(), holes);
                }

                i++; // "" is one quote
            }
            else if (dollars > 0 && !raw && (code[i] is '{' or '}') && code[i + 1] == code[i])
            {
                i++; // {{ is one bracket
            }
            else if (dollars > 0 && code[i] == '{' && Run(code, i, '{') >= braces)
            {
                var start = i + Run(code, i, '{');
                var end = Marks(code, start, code.Length).First(mark => code[mark] is '}' or ':');
                holes.Add((start, end));
                i = code.IndexOf('}', end) + braces - 1;
                value.Append('*');
                continue;
            }
            else if (!raw && !verbatim && code[i] == '\\')
            {
                i++;
            }

            value.Append(code[i]);
        }
    }

    private static int Run(string text, int at, char sign)
    {
        var end = at;
        while (end < text.Length && text[end] == sign)
        {
            end++;
        }

        return end - at;
    }

    private readonly record struct Step(int Start, int End, Literal? Text, bool Comment)
    {
        public bool IsCode => Text is null && !Comment && End == Start + 1;
    }
}
