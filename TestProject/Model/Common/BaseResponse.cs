using Newtonsoft.Json;
using TestProject.Model.Common;
using static TestProject.Model.Common.DataHelper;

namespace AccountApi.Models.Common;

public abstract class BaseResponse<T>
{
    /// <summary>
    /// 回傳代碼
    /// </summary>
    [JsonProperty("code")]
    public string ReturnCode { get; set; } = string.Empty;

    /// <summary>
    /// 回傳訊息
    /// </summary>
    [JsonProperty("message")]
    public string ReturnMsg { get; set; } = string.Empty;

    /// <summary>
    /// 回傳資料
    /// </summary>
    [JsonProperty("data")]
    public T? Data { get; set; }

    /// <summary>
    /// 透過 DataHelper 設定回傳代碼與訊息
    /// </summary>
    public void SetResponseCode(ReturnCode code, string? errorMsg = null)
    {
        ReturnCode = DataHelper.GetReturnCode(code, out string codeMsg);
        ReturnMsg = !string.IsNullOrWhiteSpace(errorMsg) ? errorMsg : codeMsg;
    }
}