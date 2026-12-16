using QuroErp.Validation;
using QuroErp.Validation.Dictionary;
using QuroErp.Validation.Rules;

namespace QuroErp.Domain.Bc.Notices;

/// <summary>The title and body a notice is saved with (bc_notice). The title is trimmed; the body is plain text kept as sent.</summary>
public sealed record NoticeContent(string Title, string Body);

/// <summary>Notice board rules BC-BR-651~656 (docs/architecture/notice-board.md).</summary>
public static class NoticeRules
{
    /// <summary>Only the author may change or delete the notice or comment (403, BC-BR-653, BC-BR-655). No args.</summary>
    public const string NotAuthorCode = "BC-E-651";

    /// <summary>Field names of the field errors (BC-BR-683), as the request properties are named in JSON.</summary>
    public const string TitleField = "title";

    public const string BodyField = "body";

    /// <summary>The notice title domain of the data dictionary (notice-board.md 1).</summary>
    public const string TitleDomainName = "Title200";

    /// <summary>Longest comment (BC-BR-655).</summary>
    public const int CommentMaxLength = 1000;

    private static readonly DataDomain CommentDomain = new("Comment1000", DataDomain.Varchar, CommentMaxLength);

    /// <summary>The title domain (200 characters).</summary>
    public static DataDomain TitleDomain => DataDictionary.Default.GetDomain(TitleDomainName);

    /// <summary>
    /// BC-BR-652: the title is required and at most 200 characters after trimming; the body is required. Every field error is
    /// returned at once (row 0, the header). The content is null when there is an error.
    /// </summary>
    public static (NoticeContent? Content, ValidationResult Errors) Normalize(string? title, string? body)
    {
        var errors = new ValidationResult();
        var trimmed = title?.Trim();
        if (RequiredRule.Check(errors, 0, TitleField, trimmed))
        {
            MaxLengthRule.Check(errors, TitleDomain, 0, TitleField, trimmed);
        }
        RequiredRule.Check(errors, 0, BodyField, body);
        return (errors.IsValid ? new NoticeContent(trimmed!, body!) : null, errors);
    }

    /// <summary>BC-BR-655: a comment is required and at most 1000 characters. The body is null when there is an error.</summary>
    public static (string? Body, ValidationResult Errors) NormalizeComment(string? body)
    {
        var errors = new ValidationResult();
        if (RequiredRule.Check(errors, 0, BodyField, body))
        {
            MaxLengthRule.Check(errors, CommentDomain, 0, BodyField, body);
        }
        return (errors.IsValid ? body : null, errors);
    }

    /// <summary>BC-BR-653, BC-BR-655: true when the signed-in user wrote the notice or comment.</summary>
    public static bool IsAuthor(long authorUserId, long appUserId) => authorUserId == appUserId;

    /// <summary>BC-BR-654: a request that sets the pinned flag to another value than the stored one needs the company menu.</summary>
    /// <param name="current">The stored flag; false for a new notice.</param>
    public static bool ChangesPin(bool current, bool requested) => current != requested;
}
