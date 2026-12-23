using AccountApi.Models.DTOs;
using AccountApi.Models.Requests;
using AccountApi.Repositories;
using Microsoft.Data.SqlClient;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using TestProject.Model.Entities;
using TestProject.Model.Response;
using static TestProject.Model.Common.DataHelper;

namespace AccountApi.Services;

public partial class MyOfficeAcpdService : IMyOfficeAcpdService
{
    private readonly IMyOfficeAcpdRepository _repository;
    private readonly ILogger<MyOfficeAcpdService> _logger;

    [GeneratedRegex(@"[^A-Z0-9]")]
    private static partial Regex NonSidCharRegex();

    public MyOfficeAcpdService(IMyOfficeAcpdRepository repository, ILogger<MyOfficeAcpdService> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    private static string GenerateSid()
    {
        var result = string.Empty;
        while (result.Length < 20)
        {
            var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).ToUpperInvariant();
            result += NonSidCharRegex().Replace(raw, string.Empty);
        }
        return result[..20];
    }

    private static AccountDto MapToDto(MyOfficeAcpdModel model) => new()
    {
        Id = model.ACPD_SID,
        Name = model.ACPD_Cname,
        Email = model.ACPD_Email
    };

    public async Task<(int StatusCode, AccountResponse Response)> CreateAsync(
        string? rawIdempotencyKey,
        AccountSaveRequest? request)
    {
        var response = new AccountResponse();

        if (!Guid.TryParse(rawIdempotencyKey, out var idempotencyKey))
        {
            response.SetResponseCode(ReturnCode.BadRequest, "缺少或不合法的 Idempotency-Key（須為 GUID 格式）。");
            return (StatusCodes.Status400BadRequest, response);
        }

        if (request is null || !request.IsValid())
        {
            response.SetResponseCode(ReturnCode.BadRequest, "name 或 email 欄位格式不正確。");
            return (StatusCodes.Status400BadRequest, response);
        }

        var trimmedName = request.GetTrimmedName();
        var trimmedEmail = request.GetTrimmedEmail();

        await using var conn = _repository.CreateConnection();
        await conn.OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();

        try
        {
            var existingKey = await _repository.GetIdempotencyAsync(idempotencyKey, conn, tx);
            if (existingKey is not null)
            {
                var existingAccount = await _repository.GetByIdAsync(existingKey.ACPD_SID, includeDeleted: true, conn, tx);
                await tx.CommitAsync();

                if (existingAccount is null || existingAccount.IsDeleted)
                {
                    response.SetResponseCode(ReturnCode.Conflict, "此 Idempotency-Key 對應的帳號已刪除。");
                    return (StatusCodes.Status409Conflict, response);
                }

                bool isSameContent =
                    string.Equals(existingKey.RequestName, trimmedName, StringComparison.Ordinal) &&
                    string.Equals(existingKey.RequestEmail, trimmedEmail, StringComparison.Ordinal);

                if (!isSameContent)
                {
                    response.SetResponseCode(ReturnCode.Conflict, "相同的 Idempotency-Key 不可用於不同的請求內容。");
                    return (StatusCodes.Status409Conflict, response);
                }

                response.SetResponseCode(ReturnCode.Success, "重送請求成功，回傳既有帳號資料。");
                response.Data = MapToDto(existingAccount);
                return (StatusCodes.Status200OK, response);
            }

            var newAccount = new MyOfficeAcpdModel
            {
                ACPD_SID = GenerateSid(),
                ACPD_Cname = trimmedName,
                ACPD_Email = trimmedEmail
            };

            var newKey = new AcpdIdempotencyModel
            {
                IdempotencyKey = idempotencyKey,
                ACPD_SID = newAccount.ACPD_SID,
                RequestName = trimmedName,
                RequestEmail = trimmedEmail
            };

            await _repository.InsertAccountAsync(newAccount, conn, tx);
            await _repository.InsertIdempotencyAsync(newKey, conn, tx);
            await tx.CommitAsync();

            response.SetResponseCode(ReturnCode.Created);
            response.Data = MapToDto(newAccount);
            return (StatusCodes.Status201Created, response);
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            await tx.RollbackAsync();
            _logger.LogWarning(ex, "Idempotency-Key 或 ACPD_SID 唯一鍵衝突");
            response.SetResponseCode(ReturnCode.Conflict);
            return (StatusCodes.Status409Conflict, response);
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task<(int StatusCode, AccountResponse Response)> GetByIdAsync(string id)
    {
        var response = new AccountResponse();
        var model = await _repository.GetByIdAsync(id);

        if (model is null)
        {
            response.SetResponseCode(ReturnCode.NotFound);
            return (StatusCodes.Status404NotFound, response);
        }

        response.SetResponseCode(ReturnCode.Success);
        response.Data = MapToDto(model);
        return (StatusCodes.Status200OK, response);
    }

    public async Task<(int StatusCode, AccountListResponse Response)> GetListAsync(string? name, string? email)
    {
        var response = new AccountListResponse();
        var models = await _repository.GetListAsync(name?.Trim(), email?.Trim());

        response.SetResponseCode(ReturnCode.Success);
        response.Data = models.Select(MapToDto).ToList();
        return (StatusCodes.Status200OK, response);
    }

    public async Task<(int StatusCode, AccountResponse Response)> UpdateAsync(string id, AccountSaveRequest? request)
    {
        var response = new AccountResponse();

        if (request is null || !request.IsValid())
        {
            response.SetResponseCode(ReturnCode.BadRequest, "name 或 email 欄位格式不正確。");
            return (StatusCodes.Status400BadRequest, response);
        }

        var trimmedName = request.GetTrimmedName();
        var trimmedEmail = request.GetTrimmedEmail();

        await using var conn = _repository.CreateConnection();
        await conn.OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();

        try
        {
            var current = await _repository.GetByIdForUpdateAsync(id, conn, tx);
            if (current is null)
            {
                await tx.RollbackAsync();
                response.SetResponseCode(ReturnCode.NotFound);
                return (StatusCodes.Status404NotFound, response);
            }

            bool isChanged =
                !string.Equals(current.ACPD_Cname, trimmedName, StringComparison.Ordinal) ||
                !string.Equals(current.ACPD_Email, trimmedEmail, StringComparison.Ordinal);

            if (!isChanged)
            {
                await tx.CommitAsync();
                response.SetResponseCode(ReturnCode.Success, "資料未變更。");
                response.Data = MapToDto(current);
                return (StatusCodes.Status200OK, response);
            }

            await _repository.UpdateAccountAsync(id, trimmedName, trimmedEmail, conn, tx);
            await tx.CommitAsync();

            response.SetResponseCode(ReturnCode.Success);
            response.Data = new AccountDto
            {
                Id = id,
                Name = trimmedName,
                Email = trimmedEmail
            };
            return (StatusCodes.Status200OK, response);
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task<(int StatusCode, EmptyResponse Response)> DeleteAsync(string id)
    {
        var response = new EmptyResponse();
        var affected = await _repository.SoftDeleteAsync(id);

        if (affected == 0)
        {
            response.SetResponseCode(ReturnCode.NotFound);
            return (StatusCodes.Status404NotFound, response);
        }

        response.SetResponseCode(ReturnCode.Success);
        return (StatusCodes.Status204NoContent, response);
    }
}