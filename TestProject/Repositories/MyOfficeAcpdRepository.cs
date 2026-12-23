using Dapper;
using Microsoft.Data.SqlClient;
using TestProject.Model.Entities;

namespace AccountApi.Repositories;

public class MyOfficeAcpdRepository : IMyOfficeAcpdRepository
{
    private readonly string _connectionString;

    public MyOfficeAcpdRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("Connection")
            ?? throw new InvalidOperationException("找不到 Connection 連線字串。");
    }

    public SqlConnection CreateConnection() => new(_connectionString);

    public async Task<AcpdIdempotencyModel?> GetIdempotencyAsync(Guid key, SqlConnection conn, SqlTransaction? tx = null)
    {
        const string sql = @"
            SELECT IdempotencyKey, ACPD_SID, RequestName, RequestEmail, CreatedAt
            FROM dbo.ACPD_Idempotency
            WHERE IdempotencyKey = @Key;";

        return await conn.QuerySingleOrDefaultAsync<AcpdIdempotencyModel>(sql, new { Key = key }, tx);
    }

    public async Task<MyOfficeAcpdModel?> GetByIdAsync(
        string id,
        bool includeDeleted = false,
        SqlConnection? conn = null,
        SqlTransaction? tx = null)
    {
        var sql = includeDeleted
            ? @"SELECT ACPD_SID, ACPD_Cname, ACPD_Email, IsDeleted, CreatedAt, UpdatedAt
                FROM dbo.MyOffice_ACPD
                WHERE ACPD_SID = @Id;"
            : @"SELECT ACPD_SID, ACPD_Cname, ACPD_Email, IsDeleted, CreatedAt, UpdatedAt
                FROM dbo.MyOffice_ACPD
                WHERE ACPD_SID = @Id AND IsDeleted = 0;";

        if (conn is not null)
        {
            return await conn.QuerySingleOrDefaultAsync<MyOfficeAcpdModel>(sql, new { Id = id }, tx);
        }

        await using var ownConn = CreateConnection();
        return await ownConn.QuerySingleOrDefaultAsync<MyOfficeAcpdModel>(sql, new { Id = id });
    }

    public async Task<MyOfficeAcpdModel?> GetByIdForUpdateAsync(string id, SqlConnection conn, SqlTransaction tx)
    {
        const string sql = @"
            SELECT ACPD_SID, ACPD_Cname, ACPD_Email, IsDeleted, CreatedAt, UpdatedAt
            FROM dbo.MyOffice_ACPD WITH (UPDLOCK)
            WHERE ACPD_SID = @Id AND IsDeleted = 0;";

        return await conn.QuerySingleOrDefaultAsync<MyOfficeAcpdModel>(sql, new { Id = id }, tx);
    }

    public async Task<IEnumerable<MyOfficeAcpdModel>> GetListAsync(string? name, string? email)
    {
        var conditions = new List<string> { "IsDeleted = 0" };
        var parameters = new DynamicParameters();

        if (!string.IsNullOrEmpty(name))
        {
            conditions.Add("ACPD_Cname COLLATE Latin1_General_CI_AS LIKE @NamePattern ESCAPE '\\'");
            parameters.Add("NamePattern", $"%{EscapeLike(name)}%");
        }

        if (!string.IsNullOrEmpty(email))
        {
            conditions.Add("ACPD_Email COLLATE Latin1_General_CI_AS LIKE @EmailPattern ESCAPE '\\'");
            parameters.Add("EmailPattern", $"%{EscapeLike(email)}%");
        }

        var sql = $@"
            SELECT ACPD_SID, ACPD_Cname, ACPD_Email, IsDeleted, CreatedAt, UpdatedAt
            FROM dbo.MyOffice_ACPD
            WHERE {string.Join(" AND ", conditions)};";

        await using var conn = CreateConnection();
        return await conn.QueryAsync<MyOfficeAcpdModel>(sql, parameters);
    }

    public async Task InsertAccountAsync(MyOfficeAcpdModel model, SqlConnection conn, SqlTransaction tx)
    {
        const string sql = @"
            INSERT INTO dbo.MyOffice_ACPD (ACPD_SID, ACPD_Cname, ACPD_Email)
            VALUES (@ACPD_SID, @ACPD_Cname, @ACPD_Email);";

        await conn.ExecuteAsync(sql, model, tx);
    }

    public async Task InsertIdempotencyAsync(AcpdIdempotencyModel model, SqlConnection conn, SqlTransaction tx)
    {
        const string sql = @"
            INSERT INTO dbo.ACPD_Idempotency (IdempotencyKey, ACPD_SID, RequestName, RequestEmail)
            VALUES (@IdempotencyKey, @ACPD_SID, @RequestName, @RequestEmail);";

        await conn.ExecuteAsync(sql, model, tx);
    }

    public async Task UpdateAccountAsync(string id, string name, string email, SqlConnection conn, SqlTransaction tx)
    {
        const string sql = @"
            UPDATE dbo.MyOffice_ACPD
            SET ACPD_Cname = @Name,
                ACPD_Email = @Email,
                UpdatedAt = SYSUTCDATETIME()
            WHERE ACPD_SID = @Id AND IsDeleted = 0;";

        await conn.ExecuteAsync(sql, new { Id = id, Name = name, Email = email }, tx);
    }

    public async Task<int> SoftDeleteAsync(string id)
    {
        const string sql = @"
            UPDATE dbo.MyOffice_ACPD
            SET IsDeleted = 1,
                UpdatedAt = SYSUTCDATETIME()
            WHERE ACPD_SID = @Id AND IsDeleted = 0;";

        await using var conn = CreateConnection();
        return await conn.ExecuteAsync(sql, new { Id = id });
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\")
             .Replace("%", "\\%")
             .Replace("_", "\\_")
             .Replace("[", "\\[");
}