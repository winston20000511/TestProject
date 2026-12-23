using Microsoft.Data.SqlClient;
using TestProject.Model.Entities;

namespace AccountApi.Repositories
{
    public interface IMyOfficeAcpdRepository
    {
        SqlConnection CreateConnection();
        Task<MyOfficeAcpdModel?> GetByIdAsync(string id, bool includeDeleted = false, SqlConnection? conn = null, SqlTransaction? tx = null);
        Task<MyOfficeAcpdModel?> GetByIdForUpdateAsync(string id, SqlConnection conn, SqlTransaction tx);
        Task<AcpdIdempotencyModel?> GetIdempotencyAsync(Guid key, SqlConnection conn, SqlTransaction? tx = null);
        Task<IEnumerable<MyOfficeAcpdModel>> GetListAsync(string? name, string? email);
        Task InsertAccountAsync(MyOfficeAcpdModel model, SqlConnection conn, SqlTransaction tx);
        Task InsertIdempotencyAsync(AcpdIdempotencyModel model, SqlConnection conn, SqlTransaction tx);
        Task<int> SoftDeleteAsync(string id);
        Task UpdateAccountAsync(string id, string name, string email, SqlConnection conn, SqlTransaction tx);
    }
}