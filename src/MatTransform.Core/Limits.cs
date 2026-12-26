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

    /// <summary>The largest request, apart from pages that take files.</summary>
    public const long Request = 1024 * 1024;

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
