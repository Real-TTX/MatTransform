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
    public const int StepsOfAProfile = 300;
    public const int RulesOfAProfile = 100;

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

    public const int FileName = 255;

    /// <summary>One price list, how many may come at once, and how much they are together.</summary>
    public const long PriceList = 100 * Megabyte;
    public const int Uploads = 10;
    public const long Upload = 200 * Megabyte;

    /// <summary>The same with what a browser writes around the files.</summary>
    public const long UploadRequest = Upload + Megabyte;

    /// <summary>A backup, and how many versions of each profile are in it. It lies in memory as a whole while it is read.</summary>
    public const long Backup = 100 * Megabyte;
    public const long BackupRequest = Backup + Megabyte;
    public const int VersionsInABackup = 20;

    /// <summary>What has to stay free on the disk beside an upload.</summary>
    public const long FreeSpace = 500 * Megabyte;

    /// <summary>JSON lies in memory as a whole while it is read.</summary>
    public const long JsonFile = 50 * Megabyte;

    /// <summary>A workbook is packed. What counts is how large it becomes: all of it, its list of texts, which lies in memory, and the number of its parts.</summary>
    public const long Unpacked = 1024 * Megabyte;
    public const long UnpackedTexts = 200 * Megabyte;
    public const int PackedParts = 10_000;

    public const long Cells = 50_000_000;

    /// <summary>Columns of a price list that are kept and shown.</summary>
    public const int Columns = 1_000;

    /// <summary>The longest name of a column. Whatever has a longer one is no list.</summary>
    public const int ColumnName = 2_000;

    /// <summary>How long a price list may take to be looked at once, in seconds.</summary>
    public const int ReadingSeconds = 120;

    /// <summary>How long one pass over all rows may take while a delivery is calculated or a file is written, in seconds.</summary>
    public const int RunSeconds = 600;

    /// <summary>Tries to sign in from one address in a minute.</summary>
    public const int SignInsAMinute = 30;

    /// <summary>Mails somebody may ask for from one address in a minute, without being signed in.</summary>
    public const int MailsAMinute = 6;

    /// <summary>Links for a new password that go to one account in an hour, which is as long as each of them lasts.</summary>
    public const int LinksAnHour = 3;

    /// <summary>Uploads of one account in a minute.</summary>
    public const int UploadsAMinute = 30;

    /// <summary>How long an invitation lasts.</summary>
    public const int InvitationDays = 7;

    public const int RecoveryCodes = 10;

    /// <summary>People on one page of the list.</summary>
    public const int PeopleAPage = 50;

    public const int DeliveriesAPage = 50;

    public const int ProfilesAPage = 50;
    public const int VersionsAPage = 50;

    /// <summary>What has gone out last, as many as the start page shows.</summary>
    public const int WrittenShown = 5;

    /// <summary>What waits for somebody, as many as the start page shows.</summary>
    public const int WaitingShown = 10;

    /// <summary>Lines on one page of the log.</summary>
    public const int LogLinesAPage = 100;

    private const long Megabyte = 1024 * 1024;
}
