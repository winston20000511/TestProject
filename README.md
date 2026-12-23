# MyOffice ACPD 帳號管理 Web API

本專案為使用 **.NET 10** 開發的帳號管理 RESTful Web API，採用 **Controller - Service - Repository** 分層架構，搭配 **Dapper** 存取本機 **SQL Server** 資料庫，並實作 **Idempotency（冪等性）機制**、**資料庫 Trigger 異動紀錄（Audit Log）**、**DTO 資料封裝** 與 **xUnit 整合測試**。

## 目錄

1. 專案技術與架構
2. 資料庫初始化
3. 連線設定與環境變數
4. 啟動專案與 API 文件
5. 自動化測試（xUnit）
6. 請求識別碼（Idempotency-Key）設計說明
7. API 端點一覽
8. 目前狀態與未完成項目

## 專案技術與架構

* **框架**：.NET 10 ASP.NET Core Web API
* **資料存取**：Dapper + Microsoft.Data.SqlClient（SQL Server）
* **序列化**：Newtonsoft.Json（統一由 `BaseResponse<T>` 輸出 `code`、`message`、`data`）
* **輸入驗證**：`BaseRequest` 抽象類別 + `override IsValid()` 與正規表達式驗證
* **API 文件**：.NET 10 內建 `OpenAPI` + `Scalar.AspNetCore`
* **自動化測試**：xUnit + `WebApplicationFactory<Program>`

```
TestProject/
├── db/
│   └── init.sql                        # 資料庫、資料表與 Trigger 初始化腳本
├── Controllers/
│   └── MyOfficeAcpdController.cs       # API 路由與 HTTP 狀態碼回應
├── Services/
│   ├── IMyOfficeAcpdService.cs
│   └── MyOfficeAcpdService.cs          # 商業邏輯、交易控制與冪等性判斷
├── Repositories/
│   ├── IMyOfficeAcpdRepository.cs
│   └── MyOfficeAcpdRepository.cs       # Dapper SQL 操作
├── Models/
│   ├── Common/                         # BaseRequest, BaseResponse<T>, DataHelper
│   ├── DTOs/                           # AccountDto（對外回傳模型）
│   ├── Entities/                       # MyOfficeAcpdModel, AcpdIdempotencyModel, AcpdAuditLogModel
│   ├── Requests/                       # AccountSaveRequest, AccountIdRequest
│   └── Responses/                      # AccountResponse, AccountListResponse, EmptyResponse
├── appsettings.json                    # 本機設定（請勿提交真實帳號密碼）
└── Program.cs                          # DI 註冊、OpenAPI/Scalar、全域例外攔截

AccountApi.Tests/
└── MyOfficeAcpdIntegrationTests.cs     # 11 項完整整合測試案例
```

## 資料庫初始化

請先在本機 SQL Server（SSMS 或 `sqlcmd`）執行初始化腳本：

```
db/init.sql
```

此腳本會建立資料庫 `Myoffice_ACPD` 與以下物件：

1. **`dbo.MyOffice_ACPD`**：帳號主資料表（含 `IsDeleted` 軟刪除欄位）。
2. **`dbo.ACPD_Idempotency`**：請求識別碼紀錄表（主鍵為 `UNIQUEIDENTIFIER`）。
3. **`dbo.ACPD_AuditLog`**：帳號異動紀錄表（直式記錄 `ColumnName`、`OldValue`、`NewValue`）。
4. **`dbo.TR_MyOffice_ACPD_AuditUpdate`**：`AFTER INSERT, UPDATE, DELETE` Trigger，自動將欄位異動寫入 `dbo.ACPD_AuditLog`（使用 `Latin1_General_CS_AS` 區分大小寫比對）。

## 連線設定與環境變數

為了避免將真實資料庫憑證提交至版本控制，建議透過**環境變數**覆蓋 `appsettings.json` 中的預設連線字串。

* **環境變數名稱**：`ConnectionStrings__Connection`

### 範例格式

**1. Windows 驗證（本機開發預設，免輸入帳密）：**

```powershell
$env:ConnectionStrings__Connection="Server=localhost;Database=Myoffice_ACPD;Trusted_Connection=True;TrustServerCertificate=True;"
```

**2. SQL Server 帳號密碼驗證：**

```powershell
$env:ConnectionStrings__Connection="Server=localhost;Database=Myoffice_ACPD;User Id=<YOUR_USER>;Password=<YOUR_PASSWORD>;TrustServerCertificate=True;"
```

> **提示**：若本機使用的是 SQL Express，請將 `Server=localhost` 改為 `Server=localhost\SQLEXPRESS`。

## 啟動專案與 API 文件

在專案根目錄（`.csproj` 所在資料夾）執行：

```powershell
# 還原套件並啟動 API
dotnet restore
dotnet run
```

預設監聽位址：

* **HTTPS**：`https://localhost:7065`
* **HTTP**：`http://localhost:5126`

啟動後可於瀏覽器開啟以下位址：

* **Scalar 互動式 API 文件**：`https://localhost:7065/scalar/v1`
* **OpenAPI JSON 規格檔**：`https://localhost:7065/openapi/v1.json`

## 自動化測試（xUnit）

整合測試位於 `AccountApi.Tests/MyOfficeAcpdIntegrationTests.cs`，共包含 **11 個端對端測試案例**（涵蓋 CRUD、Idempotency 重送/衝突、欄位篩選、軟刪除、Trigger 異動紀錄、交易回滾與模擬 API 重啟）。

執行前請先確認 SQL Server 已執行 `db/init.sql`，並設定環境變數後執行：

```powershell
# 若需指定連線字串（未設定則預設使用 localhost Windows 驗證）
$env:ConnectionStrings__Connection="Server=localhost;Database=Myoffice_ACPD;Trusted_Connection=True;TrustServerCertificate=True;"

# 執行全部測試
dotnet test
```

*(若使用 Visual Studio，請先按 `Shift + F5` 停止偵錯中的 API，再於「測試總管」點擊「全部執行」。)*

## 請求識別碼（Idempotency-Key）設計說明

### 1. 保存方式

* 在 SQL Server 中建立獨立的資料表 **`dbo.ACPD_Idempotency`**，以請求標頭 `Idempotency-Key`（限制為 GUID 格式，`UNIQUEIDENTIFIER`）作為**主鍵（PRIMARY KEY）**。
* 資料表同時保存首次成功建立的帳號 `ACPD_SID`，以及經過 `Trim()` 正規化後的原始請求內容（`RequestName`、`RequestEmail`）。
* 新增帳號與寫入 `Idempotency-Key` 包裝在同一個資料庫交易（`SqlTransaction`）中，確保原子性。
* 重送相同 `Idempotency-Key` 時，會比對請求內容（忽略 JSON 欄位順序與前後空白）：
  * 內容相同且帳號未刪除 → 回傳 `200 OK` 與既有帳號資料。
  * 內容不同或對應帳號已刪除 → 回傳 `409 Conflict`。

### 2. 選擇該做法的理由

* **跨重啟持久化**：識別碼直接保存在關聯式資料庫中，即使 API 服務重啟或多台實例負載平衡，依然能維持正確的冪等性（已由 `Case11` 驗證）。
* **強一致性與原子性**：與主表 `MyOffice_ACPD` 共用同一個 SQL Transaction，避免發生「帳號建好了但 Key 沒寫入」或「Key 寫入了但帳號建立失敗」的不一致狀態，同時利用主鍵唯一約束防止併發重複寫入。
* **無額外基礎設施依賴**：不需要額外建置 Redis 或分散式快取，簡化部署與維護成本。

### 3. 一項限制

* **無自動過期（TTL）清理機制**：`dbo.ACPD_Idempotency` 的紀錄會永久保留在資料表中。在長時間、高流量的生產環境下，資料表會持續膨脹並增加索引維護與查詢成本；後續若用於正式環境，需搭配排程工作（Background Job / SQL Agent）定期清理超過保留期限的舊識別碼，或改採具備 TTL 的儲存方案。

## API 端點一覽

| 方法 | 路徑 | 說明 | 備註 | 
| ----- | ----- | ----- | ----- | 
| `POST` | `/api/myofficeacpd` | 新增帳號 | 需於 Header 帶入 GUID 格式的 `Idempotency-Key` | 
| `GET` | `/api/myofficeacpd/{id}` | 依 ID 查詢單筆帳號 | 查無資料或已軟刪除回傳 `404` | 
| `GET` | `/api/myofficeacpd` | 查詢帳號清單 | 支援選填查詢參數 `?name=&email=`（模糊且不分大小寫） | 
| `PUT` | `/api/myofficeacpd/{id}` | 編輯帳號姓名與 Email | 內容未變更時不寫入異動紀錄 | 
| `DELETE` | `/api/myofficeacpd/{id}` | 軟刪除帳號 | 成功回傳 `204 No Content` | 

## 目前狀態與未完成項目

* **已完成**：
  * `MyOffice_ACPD`、`ACPD_Idempotency`、`ACPD_AuditLog` 資料表與 Audit Trigger (`db/init.sql`)
  * 完整 CRUD API、DTO 封裝、Regex 輸入驗證與全域 500 例外攔截
  * 冪等性（Idempotency-Key）與交易回滾保護
  * OpenAPI + Scalar 互動式文件
  * 11 項 xUnit 整合測試

* **未完成 / 未來可優化項目**：
  * **Idempotency-Key 自動清理排程**：目前尚未實作過期識別碼的定期清除機制。
  * **併發壓測與分散式鎖定**：目前僅依賴資料庫主鍵約束與 `UPDLOCK`，尚未進行高併發壓力測試。
  * **資安強化**：尚未加入認證與授權機制（如 JWT / API Key）。