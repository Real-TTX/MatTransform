using System.Net;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Mail;

namespace MatTransform.Infrastructure.Mail;

/// <summary>Writes a mail: a greeting, a sentence or two, one button and what holds for it. The same as plain text for whoever reads it like that.</summary>
internal static class LetterWriter
{
    public static Letter Write(string id, MailNote note)
    {
        var subject = TextCatalog.Get(note.Language, $"Mail.{note.Kind}.Subject", [.. note.Values]);
        var text = TextCatalog.Get(note.Language, $"Mail.{note.Kind}.Text", [.. note.Values]);
        var hello = PersonName.First(note.Name) is { } name ? TextCatalog.Get(note.Language, "MailFrame.HelloName", name) : TextCatalog.Get(note.Language, "MailFrame.Hello");
        var foot = TextCatalog.Get(note.Language, "MailFrame.Foot");
        var after = note.Link is null ? null : TextCatalog.Get(note.Language, $"Mail.{note.Kind}.After");
        var plain = string.Join("\n\n", new[] { hello, text, note.Link, after, foot }.OfType<string>());
        return new Letter(id, note.To, note.Name, subject, plain, Page(note.Language, subject, hello, text, note.Link is null ? "" : Action(note, after!), foot));
    }

    /// <summary>The button, what holds for its link, and the link itself: some mail programs show no button.</summary>
    private static string Action(MailNote note, string after) =>
        $"""
          <p style="margin:24px 0"><a href="{Safe(note.Link!)}" style="display:inline-block;padding:12px 20px;border-radius:8px;background:#4f5f2a;color:#ffffff;font-weight:600;text-decoration:none">{Safe(TextCatalog.Get(note.Language, $"Mail.{note.Kind}.Button"))}</a></p>
          <p style="margin:0 0 12px;font-size:14px;color:#5b615c">{Safe(after)}</p>
          <p style="margin:0;font-size:14px;color:#5b615c">{Safe(TextCatalog.Get(note.Language, "MailFrame.Link"))}<br><span style="word-break:break-all">{Safe(note.Link!)}</span></p>
        """;


    /// <summary>Mail programs know neither classes nor modern layout, so everything stands at the elements.</summary>
    /// <param name="action">Markup already; all else is plain text.</param>
    private static string Page(string language, string subject, string hello, string text, string action, string foot) =>
        $"""
        <!DOCTYPE html>
        <html lang="{language}">
        <head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>{Safe(subject)}</title></head>
        <body style="margin:0;padding:24px 12px;background:#eef0ee;color:#1d211e;font-family:'Segoe UI',Roboto,Helvetica,Arial,sans-serif;font-size:16px;line-height:1.5">
        <div style="max-width:520px;margin:0 auto;padding:28px 28px 20px;border-radius:12px;background:#ffffff">
          <p style="margin:0 0 16px;font-size:13px;font-weight:600;color:#4f5f2a">MatTransform</p>
          <p style="margin:0 0 12px">{Safe(hello)}</p>
          <p style="margin:0 0 12px">{Safe(text)}</p>
        {action}
          <p style="margin:24px 0 0;padding-top:16px;border-top:1px solid #dfe3df;font-size:13px;color:#5b615c">{Safe(foot)}</p>
        </div>
        </body>
        </html>
        """;

    private static string Safe(string text) => WebUtility.HtmlEncode(text);
}
