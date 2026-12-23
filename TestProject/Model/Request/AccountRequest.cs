using AccountApi.Models.Common;
using System.Text.RegularExpressions;
using TestProject.Model.Common;

namespace AccountApi.Models.Requests;

/// <summary>
/// 新增與編輯帳號的請求模型
/// </summary>
public partial class AccountSaveRequest : BaseRequest
{
    public string? Name { get; set; }
    public string? Email { get; set; }

    public string GetTrimmedName() => Name?.Trim() ?? string.Empty;
    public string GetTrimmedEmail() => Email?.Trim() ?? string.Empty;

    // 驗證規則：不可含空白，且恰好一個 @、兩側皆有字元
    [GeneratedRegex(@"^[^\s@]+@[^\s@]+$")]
    private static partial Regex EmailRegex();

    public override bool IsValid()
    {
        if (Name is null || Email is null)
            return false;

        var trimmedName = GetTrimmedName();
        var trimmedEmail = GetTrimmedEmail();

        // 姓名去除頭尾空白後須為 1–60 字元
        if (trimmedName.Length is < 1 or > 60)
            return false;

        // Email 去除頭尾空白後須為 1–60 字元，且符合正則格式
        if (trimmedEmail.Length is < 1 or > 60)
            return false;

        if (!EmailRegex().IsMatch(trimmedEmail))
            return false;

        return true;
    }
}

/// <summary>
/// 驗證 ACPD_SID 格式的請求模型（20 個大寫 ASCII 英文字母或數字）
/// </summary>
public partial class AccountIdRequest : BaseRequest
{
    public string? Id { get; set; }

    [GeneratedRegex(@"^[A-Z0-9]{20}$")]
    private static partial Regex SidRegex();

    public override bool IsValid()
    {
        return !string.IsNullOrEmpty(Id) && SidRegex().IsMatch(Id);
    }
}