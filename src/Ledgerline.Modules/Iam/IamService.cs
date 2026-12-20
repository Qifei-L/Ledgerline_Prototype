using Ledgerline.Core.Primitives;
using Ledgerline.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Iam;

public sealed record CreateBookRequest(
    string Slug,
    string Name,
    string BaseCurrency,
    string CountryCode = "KH",
    string LocalName = "",
    string LocalAddress = "",
    string VatTin = "",
    decimal AmountRoundingPrecision = 0.01m);

public sealed record CreateUserRequest(
    string Email,
    string DisplayName,
    string Password,
    bool IsOrgAdmin = false);

public sealed class IamService(
    IBookContextFactory factory,
    IPasswordHashService hasher,
    IEnumerable<IBookDataSeeder> bookSeeders)
{
    public async Task EnsureInitializedAsync(CancellationToken ct = default)
    {
        await factory.EnsureManagementSchemaAsync(ct);
        await using var db = factory.CreateManagementDb();

        if (!await db.Roles.AnyAsync(ct))
        {
            db.Roles.AddRange(
                new IamRole { Code = "ADMIN", Name = "Administrator", IsOrgAdmin = true, PermissionsCsv = "*" },
                new IamRole { Code = "ACCOUNTANT", Name = "Accountant", IsOrgAdmin = false, PermissionsCsv = "gl.read,gl.write,gl.post,reports.read" },
                new IamRole { Code = "VIEWER", Name = "Viewer (Read-Only)", IsOrgAdmin = false, PermissionsCsv = "gl.read,reports.read" });
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<bool> IsBootstrappedAsync(CancellationToken ct = default)
    {
        await using var db = factory.CreateManagementDb();
        return await db.Users.AnyAsync(ct);
    }

    public async Task<SignedInUser> BootstrapAsync(
        string adminEmail,
        string displayName,
        string password,
        string initialBookSlug,
        string initialBookName,
        string baseCurrency,
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct);
        var email = NormalizeEmail(adminEmail);
        if (string.IsNullOrWhiteSpace(password) || password.Length < 6)
            throw new ValidationDomainException("Password must be at least 6 characters.");

        await using var db = factory.CreateManagementDb();
        if (await db.Users.AnyAsync(ct))
            throw new ConflictDomainException("System is already initialized.");

        var user = new IamUser
        {
            Email = email,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? email : displayName.Trim(),
            PasswordHash = hasher.Hash(password),
            IsOrgAdmin = true,
            Active = true,
            PreferredLanguage = "en"
        };
        db.Users.Add(user);
        db.AuthAudits.Add(new AuthAuditEntry
        {
            ActorEmail = email,
            Action = "bootstrap",
            Detail = $"Initialized admin user {email}"
        });
        await db.SaveChangesAsync(ct);

        var book = await CreateBookInternalAsync(
            new CreateBookRequest(initialBookSlug, initialBookName, baseCurrency),
            user.Id,
            email,
            ct);

        user.LastBookId = book.Id;
        await db.SaveChangesAsync(ct);

        return await BuildSignedInUserAsync(user.Id, ct);
    }

    public async Task<SignedInUser> SignInAsync(string emailRaw, string password, CancellationToken ct = default)
    {
        var email = NormalizeEmail(emailRaw);
        await using var db = factory.CreateManagementDb();
        var user = await db.Users.FirstOrDefaultAsync(x => x.Email == email, ct);
        if (user == null || !user.Active || !hasher.Verify(password, user.PasswordHash))
        {
            db.AuthAudits.Add(new AuthAuditEntry
            {
                UserId = user?.Id,
                ActorEmail = email,
                Action = "sign_in_failed",
                Detail = "Invalid email or password"
            });
            await db.SaveChangesAsync(ct);
            throw new AuthenticationDomainException("Invalid email or password.");
        }

        db.AuthAudits.Add(new AuthAuditEntry
        {
            UserId = user.Id,
            ActorEmail = user.Email,
            Action = "sign_in",
            Detail = "Signed in"
        });
        await db.SaveChangesAsync(ct);
        return await BuildSignedInUserAsync(user.Id, ct);
    }

    public async Task<SignedInUser?> GetSignedInUserAsync(int userId, CancellationToken ct = default)
    {
        await using var db = factory.CreateManagementDb();
        var exists = await db.Users.AnyAsync(x => x.Id == userId && x.Active, ct);
        return exists ? await BuildSignedInUserAsync(userId, ct) : null;
    }

    public async Task<CallerContext> ResolveCallerAsync(int userId, int? bookId, CancellationToken ct = default)
    {
        await using var db = factory.CreateManagementDb();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId && x.Active, ct)
            ?? throw new AuthenticationDomainException("User session is no longer valid.");

        var books = await ListUserBooksInternalAsync(db, user, ct);
        if (books.Count == 0)
            throw new PermissionDeniedDomainException("No accessible accounting books found for this user.");

        var selected = (bookId.HasValue ? books.FirstOrDefault(b => b.BookId == bookId.Value) : null)
            ?? (user.LastBookId.HasValue ? books.FirstOrDefault(b => b.BookId == user.LastBookId.Value) : null)
            ?? books[0];

        return new CallerContext(
            user.Id,
            user.Email,
            user.DisplayName,
            selected.BookId,
            selected.Slug,
            selected.SchemaName,
            selected.Name,
            selected.BaseCurrency,
            user.IsOrgAdmin,
            selected.RoleCode,
            selected.ReadOnly);
    }

    public async Task<CallerContext> ResolveCallerBySlugAsync(int userId, string bookSlug, CancellationToken ct = default)
    {
        var slug = CodeNormalizer.NormalizeBookSlug(bookSlug);
        await using var db = factory.CreateManagementDb();
        var book = await db.Books.AsNoTracking().FirstOrDefaultAsync(b => b.Slug == slug && b.Active, ct)
            ?? throw new NotFoundDomainException($"Book '{slug}' was not found.");
        return await ResolveCallerAsync(userId, book.Id, ct);
    }

    public async Task SetLastBookAsync(int userId, int bookId, CancellationToken ct = default)
    {
        await using var db = factory.CreateManagementDb();
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == userId, ct)
            ?? throw new NotFoundDomainException("User not found.");
        user.LastBookId = bookId;
        user.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task SetLanguageAsync(int userId, string language, CancellationToken ct = default)
    {
        var lang = language == "zh" ? "zh" : "en";
        await using var db = factory.CreateManagementDb();
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == userId, ct)
            ?? throw new NotFoundDomainException("User not found.");
        user.PreferredLanguage = lang;
        user.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task<IamBook> CreateBookAsync(CallerContext actor, CreateBookRequest req, CancellationToken ct = default)
    {
        if (!actor.IsOrgAdmin)
            throw new PermissionDeniedDomainException("Only organization administrators can create accounting books.");
        return await CreateBookInternalAsync(req, actor.UserId, actor.Email, ct);
    }

    public async Task<IReadOnlyList<IamBook>> ListAllBooksAsync(CancellationToken ct = default)
    {
        await using var db = factory.CreateManagementDb();
        return await db.Books.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<IamUser>> ListUsersAsync(CallerContext actor, CancellationToken ct = default)
    {
        if (!actor.IsOrgAdmin)
            throw new PermissionDeniedDomainException("Only organization administrators can view users.");
        await using var db = factory.CreateManagementDb();
        return await db.Users.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<IamRole>> ListRolesAsync(CancellationToken ct = default)
    {
        await using var db = factory.CreateManagementDb();
        return await db.Roles.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct);
    }

    public async Task<IamUser> CreateUserAsync(CallerContext actor, CreateUserRequest req, CancellationToken ct = default)
    {
        if (!actor.IsOrgAdmin)
            throw new PermissionDeniedDomainException("Only organization administrators can create users.");
        var email = NormalizeEmail(req.Email);
        if (string.IsNullOrWhiteSpace(req.Password) || req.Password.Length < 6)
            throw new ValidationDomainException("Password must be at least 6 characters.");

        await using var db = factory.CreateManagementDb();
        if (await db.Users.AnyAsync(x => x.Email == email, ct))
            throw new ConflictDomainException($"User '{email}' already exists.");

        var user = new IamUser
        {
            Email = email,
            DisplayName = string.IsNullOrWhiteSpace(req.DisplayName) ? email : req.DisplayName.Trim(),
            PasswordHash = hasher.Hash(req.Password),
            IsOrgAdmin = req.IsOrgAdmin,
            Active = true
        };
        db.Users.Add(user);
        db.AuthAudits.Add(new AuthAuditEntry
        {
            UserId = actor.UserId,
            ActorEmail = actor.Email,
            Action = "create_user",
            Detail = $"Created user {email} (orgAdmin={req.IsOrgAdmin})"
        });
        await db.SaveChangesAsync(ct);
        return user;
    }

    public async Task GrantMembershipAsync(CallerContext actor, int userId, int bookId, string roleCode, CancellationToken ct = default)
    {
        if (!actor.IsOrgAdmin)
            throw new PermissionDeniedDomainException("Only organization administrators can manage book memberships.");
        var normRole = CodeNormalizer.NormalizeCode(roleCode, "role");
        await using var db = factory.CreateManagementDb();
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Code == normRole, ct)
            ?? throw new NotFoundDomainException($"Role '{normRole}' not found.");
        var existing = await db.Memberships.FirstOrDefaultAsync(m => m.UserId == userId && m.BookId == bookId, ct);
        if (existing != null)
        {
            existing.RoleId = role.Id;
            existing.Active = true;
        }
        else
        {
            db.Memberships.Add(new IamBookMembership { UserId = userId, BookId = bookId, RoleId = role.Id, Active = true });
        }
        db.AuthAudits.Add(new AuthAuditEntry
        {
            UserId = actor.UserId,
            ActorEmail = actor.Email,
            Action = "grant_membership",
            Detail = $"User #{userId} -> Book #{bookId} as {normRole}"
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AuthAuditEntry>> ListAuthAuditsAsync(int limit = 100, CancellationToken ct = default)
    {
        await using var db = factory.CreateManagementDb();
        return await db.AuthAudits.AsNoTracking()
            .OrderByDescending(x => x.Id)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(ct);
    }

    private async Task<IamBook> CreateBookInternalAsync(CreateBookRequest req, int creatorUserId, string actorEmail, CancellationToken ct)
    {
        var slug = CodeNormalizer.NormalizeBookSlug(req.Slug);
        var lcy = CodeNormalizer.NormalizeCurrency(req.BaseCurrency, "base_currency");
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationDomainException("Book name is required.");
        _ = new RoundingPrecision(req.AmountRoundingPrecision);

        var schemaName = $"book_{slug}";
        await using var db = factory.CreateManagementDb();
        if (await db.Books.AnyAsync(x => x.Slug == slug || x.SchemaName == schemaName, ct))
            throw new ConflictDomainException($"Book '{slug}' already exists.");

        var book = new IamBook
        {
            Slug = slug,
            SchemaName = schemaName,
            Name = req.Name.Trim(),
            BaseCurrency = lcy,
            CountryCode = string.IsNullOrWhiteSpace(req.CountryCode) ? "KH" : req.CountryCode.Trim().ToUpperInvariant(),
            Active = true
        };
        db.Books.Add(book);
        await db.SaveChangesAsync(ct);

        var adminRole = await db.Roles.FirstAsync(r => r.Code == "ADMIN", ct);
        db.Memberships.Add(new IamBookMembership
        {
            UserId = creatorUserId,
            BookId = book.Id,
            RoleId = adminRole.Id,
            Active = true
        });
        db.AuthAudits.Add(new AuthAuditEntry
        {
            UserId = creatorUserId,
            ActorEmail = actorEmail,
            Action = "create_book",
            Detail = $"Created book {slug} (schema={schemaName}, lcy={lcy})"
        });
        await db.SaveChangesAsync(ct);

        await factory.EnsureBookSchemaAsync(schemaName, ct);
        var seedCtx = new BookSeedContext(
            slug,
            schemaName,
            book.Name,
            lcy,
            req.AmountRoundingPrecision,
            book.CountryCode,
            req.LocalName.Trim(),
            req.LocalAddress.Trim(),
            req.VatTin.Trim(),
            actorEmail);
        await factory.WriteBookAsync(schemaName, lockBook: true, async bdb =>
        {
            foreach (var seeder in bookSeeders.OrderBy(s => s.Order))
                await seeder.SeedAsync(bdb, seedCtx, ct);
            return true;
        }, ct);

        return book;
    }

    private async Task<SignedInUser> BuildSignedInUserAsync(int userId, CancellationToken ct)
    {
        await using var db = factory.CreateManagementDb();
        var user = await db.Users.AsNoTracking().FirstAsync(x => x.Id == userId, ct);
        var books = await ListUserBooksInternalAsync(db, user, ct);
        return new SignedInUser(user.Id, user.Email, user.DisplayName, user.IsOrgAdmin, user.PreferredLanguage, user.LastBookId, books);
    }

    private static async Task<List<UserBookSummary>> ListUserBooksInternalAsync(ManagementDbContext db, IamUser user, CancellationToken ct)
    {
        if (user.IsOrgAdmin)
        {
            return await db.Books.AsNoTracking()
                .Where(b => b.Active)
                .OrderBy(b => b.Id)
                .Select(b => new UserBookSummary(b.Id, b.Slug, b.SchemaName, b.Name, b.BaseCurrency, b.CountryCode, "ADMIN", false))
                .ToListAsync(ct);
        }

        return await db.Memberships.AsNoTracking()
            .Where(m => m.UserId == user.Id && m.Active && m.Book.Active)
            .OrderBy(m => m.BookId)
            .Select(m => new UserBookSummary(
                m.BookId,
                m.Book.Slug,
                m.Book.SchemaName,
                m.Book.Name,
                m.Book.BaseCurrency,
                m.Book.CountryCode,
                m.Role.Code,
                m.Role.Code == "VIEWER"))
            .ToListAsync(ct);
    }

    private static string NormalizeEmail(string raw)
    {
        var email = (raw ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            throw new ValidationDomainException($"Invalid email address: '{raw}'");
        return email;
    }
}
