namespace MatTransform.Core;

/// <summary>How long and how large something may be. The forms, the services, the database and the web server use the same numbers.</summary>
public static class Limits
{
    public const int Email = 254;
    public const int PersonName = 100;
    public const int Password = 200;
    public const int MinPassword = 10;
    public const int UserAgent = 300;
    public const int Url = 500;
    public const int MailHost = 253;
    public const int MailUser = 254;

    /// <summary>The name of a target, a field, an output or a rule.</summary>
    public const int Name = 100;
    public const int Description = 500;

    /// <summary>A text in a step or an output: what is replaced, what stands between the cells.</summary>
    public const int Text = 500;

    /// <summary>The name of a column in the dictionary.</summary>
    public const int Word = 200;

    public const int FieldsOfATarget = 300;
    public const int WordsOfATarget = 2_000;
    public const int OutputsOfATarget = 50;
    public const int StepsOfARule = 300;

    /// <summary>Pairs in the word list of one step.</summary>
    public const int WordPairs = 5_000;

    /// <summary>The JSON or XML around the articles of an output.</summary>
    public const int Template = 200_000;

    /// <summary>Fields, dictionary, output or rule, as they are stored.</summary>
    public const int Document = 2 * 1024 * 1024;

    /// <summary>The values somebody tries a rule with, and how many lines of them are calculated.</summary>
    public const int TestValues = 5_000;
    public const int TestLines = 100;

    /// <summary>The largest request, apart from pages that take files.</summary>
    public const long Request = 1024 * 1024;

    /// <summary>The largest request of a rule. It carries its steps along and, while a long word list is open, the list a second time.</summary>
    public const long RuleRequest = 8 * 1024 * 1024;

    /// <summary>What is too large is still received up to here, so that the browser gets to see the answer.</summary>
    public const long Dropped = 64 * 1024 * 1024;

    /// <summary>The most values in one form; a word list of 5,000 pairs needs so many.</summary>
    public const int FormValues = 20_000;

    /// <summary>The most entries in one list of a form.</summary>
    public const int FormList = 10_000;

    /// <summary>Tries to sign in from one address in a minute.</summary>
    public const int SignInsAMinute = 30;

    /// <summary>Mails somebody may ask for from one address in a minute, without being signed in.</summary>
    public const int MailsAMinute = 6;

    /// <summary>Links for a new password that go to one account in an hour, which is as long as each of them lasts.</summary>
    public const int LinksAnHour = 3;

    /// <summary>How long an invitation lasts.</summary>
    public const int InvitationDays = 7;

    public const int RecoveryCodes = 10;

    /// <summary>People on one page of the list.</summary>
    public const int PeopleAPage = 50;

    /// <summary>Lines on one page of the log.</summary>
    public const int LogLinesAPage = 100;
}
