using Dapper;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Newtonsoft.Json;
using System.Net;
using System.Text;
using TestProject.Model.Response;

namespace AccountApi.Tests;

public class MyOfficeAcpdIntegrationTests : IClassFixture<WebApplicationFactory<Program>>, IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly string _connectionString;

    public MyOfficeAcpdIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? "Server=localhost;Database=Myoffice_ACPD;Trusted_Connection=True;TrustServerCertificate=True;";

        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
        });

        _client = _factory.CreateClient();
    }

    // 每個測試執行前清空三張表，確保測試隔離且可重複執行
    public async Task InitializeAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.ExecuteAsync(@"
            DELETE FROM dbo.ACPD_AuditLog;
            DELETE FROM dbo.ACPD_Idempotency;
            DELETE FROM dbo.MyOffice_ACPD;
        ");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static HttpRequestMessage CreatePostRequest(Guid idempotencyKey, string jsonBody)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/myofficeacpd")
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
        };
        req.Headers.Add("Idempotency-Key", idempotencyKey.ToString());
        return req;
    }

    private static async Task<T?> ReadNewtonsoftAsync<T>(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        return JsonConvert.DeserializeObject<T>(json);
    }

    // 案例 1：新增，再依 Location 查詢（回傳 201、200，查得相同帳號）
    [Fact]
    public async Task Case01_Create_And_GetByLocation_Returns201And200()
    {
        var key = Guid.NewGuid();
        var req = CreatePostRequest(key, """{"name":"測試使用者","email":"demo@example.com"}""");

        var createResp = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        Assert.NotNull(createResp.Headers.Location);

        var created = await ReadNewtonsoftAsync<AccountResponse>(createResp);
        Assert.NotNull(created?.Data);
        Assert.Equal("201", created.ReturnCode);
        Assert.Equal(20, created.Data.Id.Length);

        var getResp = await _client.GetAsync(createResp.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);

        var fetched = await ReadNewtonsoftAsync<AccountResponse>(getResp);
        Assert.Equal(created.Data.Id, fetched!.Data!.Id);
        Assert.Equal("測試使用者", fetched.Data.Name);
        Assert.Equal("demo@example.com", fetched.Data.Email);
    }

    // 案例 2：用同一識別碼重送，調整 JSON 欄位順序或加入欄位頭尾空白（回傳 200 與同一帳號 ID，資料庫只新增一筆）
    [Fact]
    public async Task Case02_Create_RetryWithSameKeyAndTrimmedReorderedBody_Returns200AndSingleRow()
    {
        var key = Guid.NewGuid();

        var firstResp = await _client.SendAsync(
            CreatePostRequest(key, """{"name":"Alice","email":"alice@example.com"}"""));
        Assert.Equal(HttpStatusCode.Created, firstResp.StatusCode);
        var firstData = await ReadNewtonsoftAsync<AccountResponse>(firstResp);

        var retryResp = await _client.SendAsync(
            CreatePostRequest(key, """{"email":"  alice@example.com  ","name":" Alice "}"""));
        Assert.Equal(HttpStatusCode.OK, retryResp.StatusCode);
        var retryData = await ReadNewtonsoftAsync<AccountResponse>(retryResp);

        Assert.Equal(firstData!.Data!.Id, retryData!.Data!.Id);

        await using var conn = new SqlConnection(_connectionString);
        var count = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.MyOffice_ACPD;");
        Assert.Equal(1, count);
    }

    // 案例 3：用同一識別碼送出不同的有效內容（回傳 409，原欄位值與資料筆數維持原樣）
    [Fact]
    public async Task Case03_Create_SameKeyDifferentBody_Returns409AndKeepsOriginal()
    {
        var key = Guid.NewGuid();
        await _client.SendAsync(CreatePostRequest(key, """{"name":"Bob","email":"bob@example.com"}"""));

        var conflictResp = await _client.SendAsync(
            CreatePostRequest(key, """{"name":"Bob2","email":"bob@example.com"}"""));
        Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);

        await using var conn = new SqlConnection(_connectionString);
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.MyOffice_ACPD;"));
        Assert.Equal("Bob", await conn.ExecuteScalarAsync<string>("SELECT ACPD_Cname FROM dbo.MyOffice_ACPD;"));
        Assert.Equal("bob@example.com", await conn.ExecuteScalarAsync<string>("SELECT ACPD_Email FROM dbo.MyOffice_ACPD;"));
    }

    // 案例 4：用新識別碼送出無效 email，修正後再送（先回 400 且無寫入，再回 201）
    [Fact]
    public async Task Case04_Create_InvalidEmailThenValidWithSameKey_Returns400Then201()
    {
        var key = Guid.NewGuid();

        var badResp = await _client.SendAsync(
            CreatePostRequest(key, """{"name":"Test","email":"invalid-email"}"""));
        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

        await using var conn = new SqlConnection(_connectionString);
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.MyOffice_ACPD;"));

        var goodResp = await _client.SendAsync(
            CreatePostRequest(key, """{"name":"Test","email":"test@example.com"}"""));
        Assert.Equal(HttpStatusCode.Created, goodResp.StatusCode);
    }

    // 案例 5：編輯姓名與 email，再依 ID 查詢；接著送缺少 email 的 PUT（更新與查詢均回傳 200 和新值；無效編輯回傳 400，新值保留）
    [Fact]
    public async Task Case05_Update_ThenGet_ThenInvalidPut_KeepsNewValue()
    {
        var createResp = await _client.SendAsync(
            CreatePostRequest(Guid.NewGuid(), """{"name":"OldName","email":"old@example.com"}"""));
        var created = await ReadNewtonsoftAsync<AccountResponse>(createResp);
        var id = created!.Data!.Id;

        // 有效編輯
        var putValidResp = await _client.PutAsync(
            $"/api/myofficeacpd/{id}",
            new StringContent("""{"name":"NewName","email":"new@example.com"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, putValidResp.StatusCode);
        var updated = await ReadNewtonsoftAsync<AccountResponse>(putValidResp);
        Assert.Equal("NewName", updated!.Data!.Name);
        Assert.Equal("new@example.com", updated.Data.Email);

        // 依 ID 查詢確認新值
        var getResp = await _client.GetAsync($"/api/myofficeacpd/{id}");
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
        var fetched = await ReadNewtonsoftAsync<AccountResponse>(getResp);
        Assert.Equal("NewName", fetched!.Data!.Name);
        Assert.Equal("new@example.com", fetched.Data.Email);

        // 送出缺少 email 的 PUT
        var putInvalidResp = await _client.PutAsync(
            $"/api/myofficeacpd/{id}",
            new StringContent("""{"name":"ShouldNotSave"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, putInvalidResp.StatusCode);

        // 確認新值仍保留
        var verifyResp = await _client.GetAsync($"/api/myofficeacpd/{id}");
        var verified = await ReadNewtonsoftAsync<AccountResponse>(verifyResp);
        Assert.Equal("NewName", verified!.Data!.Name);
        Assert.Equal("new@example.com", verified.Data.Email);
    }

    // 案例 6：建立三筆帳號，分別只符合姓名、只符合 email、兩項皆符合
    [Fact]
    public async Task Case06_GetList_FilterCombinations_ReturnExpectedCounts()
    {
        // 只符合姓名 (含 "TargetName")
        await _client.SendAsync(CreatePostRequest(Guid.NewGuid(), """{"name":"TargetName_Only","email":"other1@example.com"}"""));
        // 只符合 email (含 "targetmail")
        await _client.SendAsync(CreatePostRequest(Guid.NewGuid(), """{"name":"OtherName","email":"targetmail_only@example.com"}"""));
        // 兩項皆符合
        await _client.SendAsync(CreatePostRequest(Guid.NewGuid(), """{"name":"TargetName_Both","email":"targetmail_both@example.com"}"""));

        // 無條件：全部 3 筆
        var allResp = await ReadNewtonsoftAsync<AccountListResponse>(await _client.GetAsync("/api/myofficeacpd"));
        Assert.Equal(3, allResp!.Data!.Count());

        // 只篩選姓名：命中 2 筆（大小寫不敏感）
        var byNameResp = await ReadNewtonsoftAsync<AccountListResponse>(await _client.GetAsync("/api/myofficeacpd?name=targetname"));
        Assert.Equal(2, byNameResp!.Data!.Count());

        // 只篩選 email：命中 2 筆
        var byEmailResp = await ReadNewtonsoftAsync<AccountListResponse>(await _client.GetAsync("/api/myofficeacpd?email=TARGETMAIL"));
        Assert.Equal(2, byEmailResp!.Data!.Count());

        // 合併條件：命中 1 筆
        var bothResp = await ReadNewtonsoftAsync<AccountListResponse>(await _client.GetAsync("/api/myofficeacpd?name=targetname&email=targetmail"));
        Assert.Single(bothResp!.Data!);

        // 無命中：空陣列
        var emptyResp = await ReadNewtonsoftAsync<AccountListResponse>(await _client.GetAsync("/api/myofficeacpd?name=NotExistKeyword"));
        Assert.NotNull(emptyResp!.Data);
        Assert.Empty(emptyResp.Data);
    }

    // 案例 7：刪除後查詢同一 ID，再以有效內容更新及再次刪除（204 -> 404 -> 404 -> 404）
    [Fact]
    public async Task Case07_Delete_ThenGetPutDelete_Returns204Then404sAndHiddenFromList()
    {
        var createResp = await _client.SendAsync(
            CreatePostRequest(Guid.NewGuid(), """{"name":"ToDelete","email":"todelete@example.com"}"""));
        var id = (await ReadNewtonsoftAsync<AccountResponse>(createResp))!.Data!.Id;

        // 204 -> 404 -> 404 -> 404
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/myofficeacpd/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/myofficeacpd/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PutAsync(
            $"/api/myofficeacpd/{id}",
            new StringContent("""{"name":"TryUpdate","email":"try@example.com"}""", Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"/api/myofficeacpd/{id}")).StatusCode);

        // 清單中找不到該 ID
        var listResp = await ReadNewtonsoftAsync<AccountListResponse>(await _client.GetAsync("/api/myofficeacpd"));
        Assert.DoesNotContain(listResp!.Data!, x => x.Id == id);
    }

    // 案例 8：刪除後用原 key 重送原 POST（回傳 409，帳號未重新出現在列表中）
    [Fact]
    public async Task Case08_Delete_ThenRetryOriginalPost_Returns409AndRemainsDeleted()
    {
        var key = Guid.NewGuid();
        var body = """{"name":"DelRetry","email":"delretry@example.com"}""";

        var createResp = await _client.SendAsync(CreatePostRequest(key, body));
        var id = (await ReadNewtonsoftAsync<AccountResponse>(createResp))!.Data!.Id;

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/myofficeacpd/{id}")).StatusCode);

        var retryResp = await _client.SendAsync(CreatePostRequest(key, body));
        Assert.Equal(HttpStatusCode.Conflict, retryResp.StatusCode);

        var listResp = await ReadNewtonsoftAsync<AccountListResponse>(await _client.GetAsync("/api/myofficeacpd"));
        Assert.DoesNotContain(listResp!.Data!, x => x.Id == id);
    }

    // 案例 9：用有效 PUT 修改帳號，再送一次相同 PUT（兩次均回傳 200；用新的資料庫連線查得新值，且只新增一次異動紀錄）
    [Fact]
    public async Task Case09_Update_TwiceWithSameValue_Returns200AndAuditsOnlyOnce()
    {
        var createResp = await _client.SendAsync(
            CreatePostRequest(Guid.NewGuid(), """{"name":"BeforeName","email":"before@example.com"}"""));
        var id = (await ReadNewtonsoftAsync<AccountResponse>(createResp))!.Data!.Id;

        await using var conn = new SqlConnection(_connectionString);
        var countBeforeUpdate = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.ACPD_AuditLog WHERE ACPD_SID = @Sid;", new { Sid = id });

        var payload = """{"name":"AfterName","email":"after@example.com"}""";

        var put1 = await _client.PutAsync($"/api/myofficeacpd/{id}", new StringContent(payload, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, put1.StatusCode);

        // 用新的資料庫連線查證
        await using var verifyConn = new SqlConnection(_connectionString);
        var dbRow = await verifyConn.QuerySingleAsync<(string ACPD_Cname, string ACPD_Email)>(
            "SELECT ACPD_Cname, ACPD_Email FROM dbo.MyOffice_ACPD WHERE ACPD_SID = @Sid;", new { Sid = id });
        Assert.Equal("AfterName", dbRow.ACPD_Cname);
        Assert.Equal("after@example.com", dbRow.ACPD_Email);

        var logsAfterFirstPut = (await verifyConn.QueryAsync<(string ColumnName, string? OldValue, string? NewValue)>(
            "SELECT ColumnName, OldValue, NewValue FROM dbo.ACPD_AuditLog WHERE ACPD_SID = @Sid;", new { Sid = id })).ToList();
        Assert.Contains(logsAfterFirstPut, l => l.ColumnName == "ACPD_Cname" && l.OldValue == "BeforeName" && l.NewValue == "AfterName");
        Assert.Contains(logsAfterFirstPut, l => l.ColumnName == "ACPD_Email" && l.OldValue == "before@example.com" && l.NewValue == "after@example.com");
        Assert.True(logsAfterFirstPut.Count > countBeforeUpdate);

        // 第二次送出相同 PUT
        var put2 = await _client.PutAsync($"/api/myofficeacpd/{id}", new StringContent(payload, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, put2.StatusCode);

        var countAfterSecondPut = await verifyConn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.ACPD_AuditLog WHERE ACPD_SID = @Sid;", new { Sid = id });
        Assert.Equal(logsAfterFirstPut.Count, countAfterSecondPut);
    }

    // 案例 10：在隔離測試中讓異動紀錄寫入失敗，再以有效 PUT 修改帳號（回傳 500；帳號保留原值且異動紀錄筆數未變）
    [Fact]
    public async Task Case10_Update_WhenAuditLogFails_Returns500AndRollsBack()
    {
        var createResp = await _client.SendAsync(
            CreatePostRequest(Guid.NewGuid(), """{"name":"Original","email":"orig@example.com"}"""));
        var id = (await ReadNewtonsoftAsync<AccountResponse>(createResp))!.Data!.Id;

        await using var conn = new SqlConnection(_connectionString);
        var logCountBefore = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.ACPD_AuditLog WHERE ACPD_SID = @Sid;", new { Sid = id });

        await conn.ExecuteAsync("ALTER TABLE dbo.ACPD_AuditLog WITH NOCHECK ADD CONSTRAINT CK_Test_ForceFail CHECK (1 = 0);");
        try
        {
            var putResp = await _client.PutAsync(
                $"/api/myofficeacpd/{id}",
                new StringContent("""{"name":"ShouldRollback","email":"rollback@example.com"}""", Encoding.UTF8, "application/json"));

            Assert.Equal(HttpStatusCode.InternalServerError, putResp.StatusCode);

            await using var verifyConn = new SqlConnection(_connectionString);
            var currentName = await verifyConn.ExecuteScalarAsync<string>(
                "SELECT ACPD_Cname FROM dbo.MyOffice_ACPD WHERE ACPD_SID = @Sid;", new { Sid = id });
            var logCountAfter = await verifyConn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM dbo.ACPD_AuditLog WHERE ACPD_SID = @Sid;", new { Sid = id });

            Assert.Equal("Original", currentName);
            Assert.Equal(logCountBefore, logCountAfter);
        }
        finally
        {
            await conn.ExecuteAsync("ALTER TABLE dbo.ACPD_AuditLog DROP CONSTRAINT CK_Test_ForceFail;");
        }
    }

    // 案例 11：保留資料庫並重啟 API，再送出已成功的請求（回傳 200 與同一帳號 ID，資料庫只新增一筆）
    [Fact]
    public async Task Case11_RestartApi_KeepDatabase_RetrySucceededPost_Returns200AndSameId()
    {
        var key = Guid.NewGuid();
        var body = """{"name":"PersistUser","email":"persist@example.com"}""";

        // 第一次啟動 API 並新增成功
        var createResp = await _client.SendAsync(CreatePostRequest(key, body));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var firstId = (await ReadNewtonsoftAsync<AccountResponse>(createResp))!.Data!.Id;

        // 模擬 API 重啟：建立全新的 WebApplicationFactory 與 HttpClient（不清空資料庫）
        using var restartedFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
        });
        using var restartedClient = restartedFactory.CreateClient();

        var retryResp = await restartedClient.SendAsync(CreatePostRequest(key, body));
        Assert.Equal(HttpStatusCode.OK, retryResp.StatusCode);
        var retryId = (await ReadNewtonsoftAsync<AccountResponse>(retryResp))!.Data!.Id;

        Assert.Equal(firstId, retryId);

        await using var conn = new SqlConnection(_connectionString);
        var count = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.MyOffice_ACPD;");
        Assert.Equal(1, count);
    }
}