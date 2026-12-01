using StayBook.Helpers.Http;
using StayBook.Models.Entities;
using StayBook.Services.Errors;

namespace StayBook.Services.Validation;

/// <summary>"บอกเราหน่อย": what kind of message, the text (1–2000 characters); and the status an admin sets.</summary>
public static class SuggestionRequest
{
    public const int MessageMaxLength = 2000;

    public static SuggestionInput Validate(RequestInput input)
    {
        var errors = new Dictionary<string, string>();
        var kind = Coerce.TrimStr(input["kind"]);
        if (!Suggestion.Kinds.Contains(kind))
        {
            errors["kind"] = "กรุณาเลือกประเภทข้อความ";
        }

        var message = Coerce.TrimStr(input["message"]);
        if (message.Length == 0)
        {
            errors["message"] = "กรุณาพิมพ์ข้อความ";
        }
        else if (message.Length > MessageMaxLength)
        {
            errors["message"] = $"ข้อความยาวได้ไม่เกิน {MessageMaxLength} ตัวอักษร";
        }

        return errors.Count > 0 ? throw new ValidationException(errors) : new SuggestionInput(kind, message);
    }

    public static string ValidateStatus(RequestInput input)
    {
        var status = Coerce.TrimStr(input["status"]);
        return Suggestion.Statuses.Contains(status) ? status : throw new ValidationException("status", "สถานะไม่ถูกต้อง");
    }
}
