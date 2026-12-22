using System.Text;
using System.Text.Json;
using Ledgerline.Core.Events;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gateway;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Iam;
using Ledgerline.Modules.Journals;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Real PostgreSQL 15 integration tests covering security, audit trail, unified AI/MCP gateway,
/// and event/notification transactional safety:
///   1. IAM Auth, RBAC, Read-Only Caller Guards &amp; API Key Lifecycle (test_iam_auth_and_rbac)
///   2. Foundation Pack Audit Trail: CompanyInfo, ChangeLog, Notes/@mentions, Attachments &amp; Audit Codes (test_foundation_pack)
///   3. Unified / AI Gateway: Tool Visibility, Read/Write Isolation &amp; Exclusion Guards (test_unified_gateway)
///   4. EventBus &amp; Notifications: Typed Pub/Sub, Stream Delivery, Read Lifecycle &amp; Rollback Safety (test_events_and_notifications)
/// </summary>
[Collection("Postgres")]
public sealed class BackendSecurityAuditGatewayTests
{
    private readonly ITestOutputHelper _output;

    public BackendSecurityAuditGatewayTests(ITestOutputHelper output) => _output = output;

    private static string ResolveConnStr() =>
        Environment.GetEnvironmentVariable("DATABASE_URL") is { Length: > 0 } dbUrl
            ? ConvertUriIfNeeded(dbUrl)
            : Environment.GetEnvironmentVariable("LEDGERLINE_TEST_PG")
              ?? "Host=127.0.0.1;Port=5439;Database=ledgerline_wave1;Username=postgres";

    private static string ConvertUriIfNeeded(string raw)
    {
        if (!raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)
            && !raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase))
            return raw;
        var uri = new Uri(raw);
        var userInfo = uri.UserInfo.Split(':');
        var b = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = userInfo.Length > 0 ? Uri.UnescapeDataString(userInfo[0]) : "postgres",
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : ""
        };
        return b.ConnectionString;
    }

    private static PostgresBookContextFactory BuildFactory(string connStr) =>
        new(
            new PersistenceOptions { ConnectionString = connStr },
            [
                new IamDbConfig(),
                new IamApiKeyDbConfig(),
                new GatewayManagementDbConfig()
            ],
            [
                new FoundationDbConfig(),
                new RustSetupParityDbConfig(),
                new GlDbConfig(),
                new GlAnalysisDbConfig(),
                new BankDbConfig(),
                new JournalsDbConfig(),
                new PlatformCollaborationDbConfig(),
                new PlatformToolsDbConfig()
            ],
            [new GlImmutabilityInitializer()]);

    private static async Task<(PostgresBookContextFactory Factory, string Schema, CallerContext Caller, string ConnStr)> CreateIsolatedBookAsync()
    {
        var connStr = ResolveConnStr();
        var schema = $"book_sa_{Guid.NewGuid():N}"[..24];
        var factory = BuildFactory(connStr);

        await factory.EnsureManagementSchemaAsync();
        await factory.EnsureBookSchemaAsync(schema);

        var seedCtx = new BookSeedContext("satest", schema, "Security Audit Co", "USD", 0.01m, "KH", "", "", "", "sa@ledgerline.local");
        await factory.WriteBookAsync(schema, lockBook: true, async db =>
        {
            await new FoundationBookSeeder().SeedAsync(db, seedCtx);
            await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
            await new GlBookSeeder().SeedAsync(db, seedCtx);
            return true;
        });

        var caller = new CallerContext(1, "sa@ledgerline.local", "SA Tester", 1, "satest", schema, "Security Audit Co", "USD", true, "ADMIN", false);
        var acctSvc = new GlAccountService(factory);
        await acctSvc.SeedStandardCoaAsync(caller);
        return (factory, schema, caller, connStr);
    }

    private static async Task DropSchemaAsync(string connStr, string schema)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""DROP SCHEMA IF EXISTS "{schema}" CASCADE;""";
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed record TestVoucherPostedEvent(string VoucherNo, string Actor, DateTime OccurredAtUtc) : IDomainEvent;

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendIAM")]
    public async Task Iam_Auth_Rbac_ReadOnlyGuard_And_ApiKeyLifecycle_WorkOnRealPostgres()
    {
        var connStr = ResolveConnStr();
        var factory = BuildFactory(connStr);
        var tag = Guid.NewGuid().ToString("N")[..8];
        var bookSlug = $"sa{tag}";
        string? createdSchema = null;
        var createdUserIds = new List<int>();
        int? createdBookId = null;

        await using var _ = factory;
        try
        {
            var hasher = new Pbkdf2PasswordHashService();
            var iamSvc = new IamService(factory, hasher, [new FoundationBookSeeder(), new RustSetupBookSeeder(), new GlBookSeeder()]);
            var apiKeySvc = new IamApiKeyService(factory);
            var foundationSvc = new FoundationService(factory);
            var voucherSvc = new VoucherService(factory);

            await iamSvc.EnsureInitializedAsync();

            var bootstrapCaller = new CallerContext(0, $"boot-{tag}@ledgerline.local", "Bootstrap", 0, "", "", "", "USD", true, "ADMIN", false);

            var adminUser = await iamSvc.CreateUserAsync(bootstrapCaller, new CreateUserRequest(
                $"admin-{tag}@ledgerline.local", "SA Admin", "AdminPass!1", IsOrgAdmin: true));
            createdUserIds.Add(adminUser.Id);

            var adminCaller = new CallerContext(adminUser.Id, adminUser.Email, adminUser.DisplayName, 0, "", "", "", "USD", true, "ADMIN", false);

            var book = await iamSvc.CreateBookAsync(adminCaller, new CreateBookRequest(
                bookSlug, "IAM Security Test Co", "USD", CountryCode: "KH"));
            createdBookId = book.Id;
            createdSchema = book.SchemaName;

            var acctUser = await iamSvc.CreateUserAsync(adminCaller, new CreateUserRequest(
                $"acct-{tag}@ledgerline.local", "SA Accountant", "AcctPass!1", IsOrgAdmin: false));
            var viewerUser = await iamSvc.CreateUserAsync(adminCaller, new CreateUserRequest(
                $"viewer-{tag}@ledgerline.local", "SA Viewer", "ViewerPass!1", IsOrgAdmin: false));
            createdUserIds.Add(acctUser.Id);
            createdUserIds.Add(viewerUser.Id);

            await iamSvc.GrantMembershipAsync(adminCaller, acctUser.Id, book.Id, "ACCOUNTANT");
            await iamSvc.GrantMembershipAsync(adminCaller, viewerUser.Id, book.Id, "VIEWER");

            await Assert.ThrowsAsync<AuthenticationDomainException>(() => iamSvc.SignInAsync(viewerUser.Email, "WrongPassword!"));
            var signedInViewer = await iamSvc.SignInAsync(viewerUser.Email, "ViewerPass!1");
            Assert.Equal(viewerUser.Id, signedInViewer.UserId);

            var viewerCaller = await iamSvc.ResolveCallerAsync(viewerUser.Id, book.Id);
            var acctCaller = await iamSvc.ResolveCallerAsync(acctUser.Id, book.Id);
            Assert.True(viewerCaller.ReadOnly);
            Assert.False(acctCaller.ReadOnly);

            await Assert.ThrowsAsync<PermissionDeniedDomainException>(() => iamSvc.ListUsersAsync(viewerCaller));
            await Assert.ThrowsAsync<PermissionDeniedDomainException>(() =>
                iamSvc.CreateUserAsync(acctCaller, new CreateUserRequest($"unauth-{tag}@ledgerline.local", "Nope", "Pass!123")));

            await Assert.ThrowsAsync<ValidationDomainException>(() =>
                iamSvc.UpdateUserAsync(adminCaller, adminUser.Id, new UpdateUserRequest(adminUser.DisplayName, true, false)));

            var info = await foundationSvc.GetCompanyInfoAsync(viewerCaller);
            Assert.NotNull(info);

            await Assert.ThrowsAsync<PermissionDeniedDomainException>(() =>
                foundationSvc.UpdateCompanyInfoAsync(viewerCaller, new UpdateCompanyInfoRequest(
                    "Tampered", "", "", "", "", "KH", "", "", "", "", "en", info.Version)));
            await Assert.ThrowsAsync<PermissionDeniedDomainException>(() =>
                voucherSvc.CreateDraftAsync(viewerCaller, new SaveVoucherRequest(
                    null, new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 1),
                    "Blocked Viewer Draft", "BLK-1", "GENJNL", null, [])));

            // API key lifecycle
            var createdKey = await apiKeySvc.CreateAsync(acctUser.Id, new CreateApiKeyRequest($"ro-key-{tag}", ReadOnly: true, ExpiresInDays: 7));
            Assert.StartsWith("llk_", createdKey.PlaintextKey, StringComparison.Ordinal);

            var validIdentity = await apiKeySvc.ValidateAsync(createdKey.PlaintextKey);
            Assert.NotNull(validIdentity);
            Assert.True(validIdentity!.ReadOnly);
            Assert.Null(await apiKeySvc.ValidateAsync("llk_invalid_key"));

            await apiKeySvc.RevokeAsync(acctUser.Id, createdKey.Id);
            Assert.Null(await apiKeySvc.ValidateAsync(createdKey.PlaintextKey));

            // Membership revocation blocks ResolveCallerAsync
            var viewerMem = (await iamSvc.ListMembershipsAsync(adminCaller, book.Id)).Single(m => m.UserId == viewerUser.Id);
            await iamSvc.RevokeMembershipAsync(adminCaller, viewerMem.Id);
            await Assert.ThrowsAsync<PermissionDeniedDomainException>(() => iamSvc.ResolveCallerAsync(viewerUser.Id, book.Id));

            var audits = await iamSvc.ListAuthAuditsAsync(100);
            Assert.Contains(audits, a => a.Action == "sign_in_failed" && a.ActorEmail == viewerUser.Email);
            Assert.Contains(audits, a => a.Action == "sign_in" && a.ActorEmail == viewerUser.Email);
            _output.WriteLine($"[IAM OK] Book={bookSlug}, RBAC read-only guard verified, API key revoked cleanly");
        }
        finally
        {
            await using (var db = factory.CreateManagementDb())
            {
                if (createdBookId.HasValue)
                {
                    var bookRow = await db.Set<IamBook>().FirstOrDefaultAsync(b => b.Id == createdBookId.Value);
                    if (bookRow != null) db.Set<IamBook>().Remove(bookRow);
                }
                if (createdUserIds.Count > 0)
                {
                    var userRows = await db.Set<IamUser>().Where(u => createdUserIds.Contains(u.Id)).ToListAsync();
                    if (userRows.Count > 0) db.Set<IamUser>().RemoveRange(userRows);
                }
                var auditRows = await db.Set<AuthAuditEntry>().Where(a => a.ActorEmail.Contains(tag)).ToListAsync();
                if (auditRows.Count > 0) db.Set<AuthAuditEntry>().RemoveRange(auditRows);
                await db.SaveChangesAsync();
            }
            if (!string.IsNullOrEmpty(createdSchema))
                await DropSchemaAsync(connStr, createdSchema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendFoundationAudit")]
    public async Task Foundation_AuditTrail_ChangeLog_Notes_Attachments_And_AuditCodes_WorkOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var foundationSvc = new FoundationService(factory);
            var collabSvc = new PlatformCollaborationService(factory);
            var acctSvc = new GlAccountService(factory);
            var voucherSvc = new VoucherService(factory);

            var init = await foundationSvc.GetCompanyInfoAsync(caller);
            var updated = await foundationSvc.UpdateCompanyInfoAsync(caller, new UpdateCompanyInfoRequest(
                Name: "Ledgerline Audit Co., Ltd.", LocalName: "លេជឺឡាញ", Address: "St 271", Address2: "",
                City: "Phnom Penh", CountryCode: "kh", LocalAddress: "ភ្នំពេញ", VatTin: "K001-902600123",
                Phone: "+85512345678", Email: "finance@ledgerline.local", Language: "en",
                ExpectedVersion: init.Version, FiscalYearStartMonth: 4));

            Assert.Equal("KH", updated.CountryCode);
            Assert.Equal(init.Version + 1, updated.Version);

            await Assert.ThrowsAsync<ConflictDomainException>(() =>
                foundationSvc.UpdateCompanyInfoAsync(caller, new UpdateCompanyInfoRequest(
                    "Stale Write", "", "", "", "", "KH", "", "", "", "", "en", init.Version)));

            var companyLogs = await foundationSvc.ListChangeLogsAsync(caller, "company_info");
            Assert.Contains(companyLogs, l => l.FieldName == "name" && l.NewValue == "Ledgerline Audit Co., Ltd.");

            var customSrc = await foundationSvc.UpsertSourceCodeAsync(caller, "CUSTOMSRC", "Custom Audit Source");
            Assert.Equal("CUSTOMSRC", customSrc.Code);
            await Assert.ThrowsAsync<ValidationDomainException>(() => foundationSvc.DeleteSourceCodeAsync(caller, "GENJNL"));
            await foundationSvc.DeleteSourceCodeAsync(caller, "CUSTOMSRC");

            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var rev = accounts.First(a => a.Code.StartsWith("4"));
            var asset = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1188", Name: "Audit Cash Clearing", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: true));

            var draft = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 1),
                "Audit Trail Voucher", "AUD-01", "GENJNL", "CORR",
                [
                    new VoucherLineInput(asset.Id, "Clearing Dr", 500m),
                    new VoucherLineInput(rev.Id, "Revenue Cr", -500m)
                ]));
            var posted = await voucherSvc.PostVoucherAsync(caller, draft.Id);

            var pdfBytes = Encoding.UTF8.GetBytes("%PDF-1.4 fake audit receipt");
            var att = await foundationSvc.UploadAttachmentAsync(caller, new UploadAttachmentRequest(
                draft.SystemId, "JournalVoucher", "receipt.pdf", "application/pdf", Convert.ToBase64String(pdfBytes)));
            Assert.Single(await foundationSvc.ListAttachmentsAsync(caller, draft.SystemId));
            Assert.Equal(pdfBytes, (await foundationSvc.GetAttachmentAsync(caller, att.SystemId)).Content);

            var note = await collabSvc.AddNoteAsync(caller, new CreateRecordNoteRequest(
                "JournalVoucher", draft.SystemId, "Please review @reviewer@ledgerline.local", Pinned: true, LinkPath: $"/gl/vouchers/{draft.Id}"));
            Assert.True(note.Pinned);

            var reviewerCaller = caller with { Email = "reviewer@ledgerline.local" };
            var mentionNotifs = await collabSvc.ListNotificationsAsync(reviewerCaller, unreadOnly: true);
            Assert.Contains(mentionNotifs, n => n.Category == "MENTION");

            await Assert.ThrowsAsync<ValidationDomainException>(() =>
                collabSvc.AddLinkAsync(caller, new CreateRecordLinkRequest("JournalVoucher", draft.SystemId, "Bad", "javascript:alert(1)")));
            var tag1 = await collabSvc.AddTagAsync(caller, new CreateRecordTagRequest("JournalVoucher", draft.SystemId, "AUDITED"));
            var tag2 = await collabSvc.AddTagAsync(caller, new CreateRecordTagRequest("JournalVoucher", draft.SystemId, "AUDITED"));
            Assert.Equal(tag1.Id, tag2.Id);

            await foundationSvc.DeleteAttachmentAsync(caller, att.SystemId);
            _output.WriteLine($"[FOUNDATION AUDIT OK] Company logs={companyLogs.Count}, Mention notifs={mentionNotifs.Count}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendGateway")]
    public async Task Gateway_ReadWriteIsolation_And_ExclusionGuards_WorkOnRealPostgres()
    {
        var connStr = ResolveConnStr();
        var factory = BuildFactory(connStr);
        var actor = $"gw-test-{Guid.NewGuid():N}"[..20] + "@ledgerline.local";

        await using var _ = factory;
        try
        {
            await factory.EnsureManagementSchemaAsync();

            var gw = new GatewayService(new DefaultEndpointDataSource([]), factory);
            var httpCtx = new DefaultHttpContext();

            // 1. Tool visibility hides call_api_write for read-only callers
            var rwTools = gw.GetVisibleTools(readOnly: false);
            var roTools = gw.GetVisibleTools(readOnly: true);
            Assert.Contains(rwTools, t => t.Name == GatewayService.CallApiWriteTool);
            Assert.DoesNotContain(roTools, t => t.Name == GatewayService.CallApiWriteTool);

            // 2. Skill catalog lookup
            var skills = gw.ListSkills();
            Assert.Contains(skills, s => s.Topic == "gl_voucher_posting");
            await Assert.ThrowsAsync<NotFoundDomainException>(() =>
                gw.ExecuteAsync(httpCtx, actor, readOnly: true, GatewayService.GetSkillTool,
                    new Dictionary<string, JsonElement> { ["topic"] = JsonSerializer.SerializeToElement("nonexistent_skill") }));

            // 3. Read-only caller rejected on call_api_write
            await Assert.ThrowsAsync<PermissionDeniedDomainException>(() =>
                gw.ExecuteAsync(httpCtx, actor, readOnly: true, GatewayService.CallApiWriteTool,
                    new Dictionary<string, JsonElement>
                    {
                        ["method"] = JsonSerializer.SerializeToElement("POST"),
                        ["path"] = JsonSerializer.SerializeToElement("/api/v1/books/demo/foundation/notes")
                    }));

            // 4. Hard-excluded auth/gateway control-plane paths rejected even for write callers
            await Assert.ThrowsAsync<PermissionDeniedDomainException>(() =>
                gw.ExecuteAsync(httpCtx, actor, readOnly: false, GatewayService.CallApiWriteTool,
                    new Dictionary<string, JsonElement>
                    {
                        ["method"] = JsonSerializer.SerializeToElement("POST"),
                        ["path"] = JsonSerializer.SerializeToElement("/api/v1/auth/sign-in")
                    }));

            _output.WriteLine($"[GATEWAY OK] RW tools={rwTools.Count}, RO tools={roTools.Count}, Skills={skills.Count}, control-plane exclusion enforced");
        }
        finally
        {
            await using var db = factory.CreateManagementDb();
            var rows = await db.Set<GatewayConfirmationToken>().Where(t => t.Actor == actor).ToListAsync();
            if (rows.Count > 0)
            {
                db.Set<GatewayConfirmationToken>().RemoveRange(rows);
                await db.SaveChangesAsync();
            }
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendEventsNotifications")]
    public async Task EventBus_And_Notifications_ReadLifecycle_And_RollbackSafety_WorkOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var collabSvc = new PlatformCollaborationService(factory);

            // 1. InProcessEventBus typed pub/sub + live stream delivery
            var bus = new InProcessEventBus();
            var (subId, reader) = bus.SubscribeStream();
            try
            {
                await bus.PublishAsync(new TestVoucherPostedEvent("JV-100", caller.Email, DateTime.UtcNow));
                Assert.Single(bus.GetRecentEvents(eventType: nameof(TestVoucherPostedEvent), limit: 10));
                Assert.True(reader.TryRead(out var env));
                Assert.Equal(nameof(TestVoucherPostedEvent), env!.EventType);
            }
            finally
            {
                bus.UnsubscribeStream(subId);
            }

            // 2. Persisted Notification lifecycle: create -> list unread -> mark read -> mark all read
            var n1 = await collabSvc.CreateNotificationAsync(caller, new CreateNotificationRequest(
                caller.Email, "APPROVAL", "Voucher JV-100 ready", "Please review", "/gl/vouchers/1"));
            var n2 = await collabSvc.CreateNotificationAsync(caller, new CreateNotificationRequest(
                caller.Email, "SYSTEM", "Period closing reminder", "Month end approaching", "/gl/close"));

            Assert.Equal(2, (await collabSvc.ListNotificationsAsync(caller, unreadOnly: true)).Count);
            await collabSvc.MarkNotificationReadAsync(caller, n1.Id);
            Assert.Single(await collabSvc.ListNotificationsAsync(caller, unreadOnly: true));
            await collabSvc.MarkAllNotificationsReadAsync(caller);
            Assert.Empty(await collabSvc.ListNotificationsAsync(caller, unreadOnly: true));

            // 3. Rolled-back transaction must NOT persist phantom notifications
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                factory.WriteBookAsync<int>(schema, lockBook: false, async db =>
                {
                    db.Set<UserNotification>().Add(new UserNotification
                    {
                        RecipientEmail = caller.Email,
                        Category = "PHANTOM",
                        Title = "Should roll back",
                        Message = "Never persisted"
                    });
                    await db.SaveChangesAsync();
                    throw new InvalidOperationException("Simulated rollback");
                }));

            var allAfterRollback = await collabSvc.ListNotificationsAsync(caller, unreadOnly: false);
            Assert.DoesNotContain(allAfterRollback, n => n.Category == "PHANTOM");
            _output.WriteLine($"[EVENTS & NOTIFS OK] Stream verified, {allAfterRollback.Count} persisted notifs, zero phantom rows after rollback");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }
}
