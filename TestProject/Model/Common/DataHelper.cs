namespace TestProject.Model.Common
{
    public class DataHelper
    {
        /// <summary>
        /// 回傳代碼
        /// </summary>
        public enum ReturnCode
        {
            Success = 0,
            Created = 1,
            BadRequest = 400,
            NotFound = 404,
            Conflict = 409,
            InternalServerError = 500
        }
        
        /// <summary>
        /// Gets the HTTP return code and its associated message for a return code value.
        /// </summary>
        /// <remarks>Unknown return code values are treated as internal server errors.</remarks>
        /// <param name="code">The return code to convert.</param>
        /// <param name="codeMsg">When this method returns, contains the localized message describing the return code.</param>
        /// <returns>The HTTP status code as a string.</returns>
        public static string GetReturnCode(ReturnCode code, out string codeMsg)
        {
            switch (code)
            {
                case ReturnCode.Success:
                    codeMsg = "成功";
                    return "200";

                case ReturnCode.Created:
                    codeMsg = "建立成功";
                    return "201";

                case ReturnCode.BadRequest:
                    codeMsg = "輸入參數錯誤";
                    return "400";

                case ReturnCode.NotFound:
                    codeMsg = "找不到指定的資料";
                    return "404";

                case ReturnCode.Conflict:
                    codeMsg = "資料或請求識別碼衝突";
                    return "409";

                case ReturnCode.InternalServerError:
                default:
                    codeMsg = "伺服器發生未預期的錯誤，請稍後再試。";
                    return "500";
            }
        }
    }
}
