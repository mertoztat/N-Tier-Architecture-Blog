using BlogAPI.Core.Services;
using BlogAPI.Data.Context;
using BlogAPI.Data.UnitOfWorks;
using BlogAPI.Entity.Dtos.Images;
using BlogAPI.Entity.Entities;
using BlogAPI.Service.Helpers.Images;
using BlogAPI.Service.Services.Abstractions;
using BlogAPI.Service.Services.Concretes;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BlogAPI.Tests.Infrastructure;

/// <summary>
/// A tiny "application" per test: a real SQLite in-memory database (so foreign keys, the Identity tables and the
/// seed roles behave like in production) and the real services, wired like the API wires them.
/// Only the things that touch the outside world are fakes: the current user and the image files on disk.
/// One scope = one HTTP request, so every service in a test shares the same DbContext.
/// </summary>
public sealed class TestApp : IDisposable
{
    public const string Password = "Test123";

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;

    public ICurrentUserService CurrentUser { get; } = Substitute.For<ICurrentUserService>();
    public IImageHelper Images { get; } = Substitute.For<IImageHelper>();

    public TestApp()
    {
        // The in-memory database lives as long as this connection is open.
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection));
        services.AddIdentityCore<AppUser>(options =>
            {
                // Same options as DataLayerExtensions.
                options.Password.RequireDigit = true;
                options.Password.RequiredLength = 6;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireLowercase = false;
                options.User.RequireUniqueEmail = true;
            })
            .AddRoles<AppRole>()
            .AddEntityFrameworkStores<AppDbContext>();
        services.AddAutoMapper(typeof(ArticleService).Assembly);
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddSingleton(CurrentUser);
        services.AddSingleton(Images);
        services.AddScoped<IArticleService, ArticleService>();
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IProfileService, ProfileService>();

        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateAsyncScope();

        Db.Database.EnsureCreated(); // also applies the HasData seed (roles, seed users, categories, articles)

        // Image uploads never touch the disk; the fake returns "<folder>/<name>_new.png".
        Images.UploadImage(default!, default!, default, default!).ReturnsForAnyArgs(call =>
            Task.FromResult(new ImageUploadedDto { FullName = $"{call.ArgAt<string>(3)}/{call.ArgAt<string>(0)}_new.png" }));
    }

    public T Get<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    public AppDbContext Db => Get<AppDbContext>();
    public IArticleService Articles => Get<IArticleService>();
    public ICategoryService Categories => Get<ICategoryService>();
    public IUserService Users => Get<IUserService>();
    public IProfileService Profile => Get<IProfileService>();

    /// <summary>Makes the fake "current user" the given user with the given roles.</summary>
    public void SignInAs(AppUser user, params string[] roles)
    {
        CurrentUser.UserId.Returns(user.Id);
        CurrentUser.UserName.Returns($"{user.FirstName} {user.LastName}");
        CurrentUser.IsInRole(default!).ReturnsForAnyArgs(call => roles.Contains(call.Arg<string>()));
    }

    public async Task<AppUser> CreateUserAsync(string email, params string[] roles)
    {
        var userManager = Get<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
        var user = new AppUser { Id = Guid.NewGuid(), UserName = email, Email = email, FirstName = "Test", LastName = email.Split('@')[0] };

        var created = await userManager.CreateAsync(user, Password);
        if (!created.Succeeded) throw new InvalidOperationException(string.Join(", ", created.Errors.Select(e => e.Description)));

        if (roles.Length > 0)
        {
            var added = await userManager.AddToRolesAsync(user, roles);
            if (!added.Succeeded) throw new InvalidOperationException(string.Join(", ", added.Errors.Select(e => e.Description)));
        }

        return user;
    }

    public async Task<Category> CreateCategoryAsync(string name)
    {
        var category = new Category { Id = Guid.NewGuid(), Name = name, CreatedBy = "test", CreatedDate = DateTime.Now };
        Db.Categories.Add(category);
        await Db.SaveChangesAsync();
        return category;
    }

    public async Task<Article> CreateArticleAsync(Guid userId, Guid categoryId, string title, DateTime? createdDate = null, Image? image = null)
    {
        var article = new Article
        {
            Id = Guid.NewGuid(), Title = title, Content = "content", UserId = userId, CategoryId = categoryId,
            CreatedBy = "test", CreatedDate = createdDate ?? DateTime.Now, Image = image
        };
        Db.Articles.Add(article);
        await Db.SaveChangesAsync();
        return article;
    }

    public async Task<Image> CreateImageAsync(string fileName)
    {
        var image = new Image { Id = Guid.NewGuid(), FileName = fileName, FileType = "image/png", CreatedBy = "test", CreatedDate = DateTime.Now };
        Db.Images.Add(image);
        await Db.SaveChangesAsync();
        return image;
    }

    /// <summary>
    /// A fake upload. <paramref name="length"/> is what the validators see as the size; the content starts with the
    /// real file signature of the extension (so it passes the content check) unless <paramref name="content"/> is given.
    /// </summary>
    public static IFormFile FakeFile(string fileName = "photo.png", string contentType = "image/png", long length = 1024, byte[]? content = null)
        => new FormFile(new MemoryStream(content ?? SignatureFor(fileName)), 0, length, "Photo", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType
        };

    /// <summary>The first bytes of a real jpg / png / webp file; anything else gets non-image bytes.</summary>
    public static byte[] SignatureFor(string fileNameOrExtension)
    {
        var bytes = new byte[32];
        switch (Path.GetExtension(fileNameOrExtension).ToLowerInvariant())
        {
            case ".jpg" or ".jpeg":
                new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }.CopyTo(bytes, 0);
                break;
            case ".png":
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
                break;
            case ".webp":
                "RIFF"u8.CopyTo(bytes);
                "WEBP"u8.CopyTo(bytes.AsSpan(8));
                break;
            default:
                "not an image"u8.CopyTo(bytes);
                break;
        }
        return bytes;
    }

    public void Dispose()
    {
        // UnitOfWork is IAsyncDisposable only, so the container must be disposed asynchronously.
        _scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _provider.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _connection.Dispose();
    }
}
