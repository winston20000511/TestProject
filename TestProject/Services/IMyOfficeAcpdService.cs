using AccountApi.Models.Requests;
using TestProject.Model.Response;

namespace AccountApi.Services
{
    public interface IMyOfficeAcpdService
    {
        Task<(int StatusCode, AccountResponse Response)> CreateAsync(string? rawIdempotencyKey, AccountSaveRequest? request);
        Task<(int StatusCode, EmptyResponse Response)> DeleteAsync(string id);
        Task<(int StatusCode, AccountResponse Response)> GetByIdAsync(string id);
        Task<(int StatusCode, AccountListResponse Response)> GetListAsync(string? name, string? email);
        Task<(int StatusCode, AccountResponse Response)> UpdateAsync(string id, AccountSaveRequest? request);
    }
}