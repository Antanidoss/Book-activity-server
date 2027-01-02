using HotChocolate.Data;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Infrastructure.Data.Intefaces;
using BookActivity.Shared.Interfaces;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BookActivity.Infrastructure.Data.Graphql.Extensions;
using BookActivity.Infrastructure.Data.Graphql.Queries;
using BookActivity.Infrastructure.Data.Graphql;
using System.Collections.Generic;
using System.Linq;
using BookActivity.Domain.Interfaces;
using System;
using Microsoft.AspNetCore.Http;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Infrastructure.Data.Reader;
using MediatR;

namespace BookActivity.Infrastructure.Data
{
    public sealed class ModuleConfiguration : IModuleConfiguration
    {
        public IServiceCollection ConfigureDI(IServiceCollection services, IConfiguration configuration)
        {
            services.AddHttpContextAccessor();
            services.AddDbContext<BookActivityContext>();
            services.AddScoped<Outbox.OutboxDispatcher>();
            services.AddHostedService<DatabaseInitializationService>();
            services.AddDataProtection()
                .SetApplicationName("BookActivity")
                .PersistKeysToDbContext<BookActivityContext>();
            services.AddHostedService<Outbox.OutboxWorker>();
            services.AddScoped<IDbContext>(provider => provider.GetRequiredService<BookActivityContext>());
            services.AddScoped<IRequestHandler<CreatePublicBook, ReaderFileResult>, ReaderFileHandler>();
            services.AddScoped<IRequestHandler<CreateReaderBook, ReaderFileResult>, ReaderFileHandler>();
            services.AddScoped<IRequestHandler<CreatePaperBook, ReaderFileResult>, ReaderFileHandler>();
            services.AddScoped<IRequestHandler<CreateCompletedBook, ReaderFileResult>, ReaderFileHandler>();
            services.AddScoped<IRequestHandler<UploadReaderFile, ReaderFileResult>, ReaderFileHandler>();
            services.AddScoped<IRequestHandler<DownloadReaderFile, ReaderFileResult>, ReaderFileHandler>();
            services.AddScoped<IRequestHandler<DeleteReaderFile, ReaderFileResult>, ReaderFileHandler>();
            services.AddScoped<IRequestHandler<SearchBooks, System.Linq.IQueryable<Book>>, CatalogQueryHandlers>();
            services.AddScoped<IRequestHandler<FindCatalogAuthors, AuthorSuggestions>, CatalogLookupHandler>();
            services.AddScoped<IRequestHandler<FindCatalogCategories, CategorySuggestions>, CatalogLookupHandler>();
            services.AddScoped<IRequestHandler<GetCatalogDetails, Book[]>, CatalogLookupHandler>();
            services.AddScoped<IRequestHandler<FindCatalogTags, string[]>, CatalogLookupHandler>();
            services.AddScoped<IRequestHandler<GetCatalogTags, string[]>, CatalogLookupHandler>();
            services.AddScoped<IRequestHandler<GetBookRatings, IReadOnlyDictionary<Guid, BookRating>>,
                GetBookRatingsHandler>();
            services.AddScoped<IRequestHandler<GetLibraryPicks, LibrarySection[]>, LibraryPicksHandler>();
            services.AddScoped<IRequestHandler<GetReaderPicks, ReaderSection[]>, ReaderPicksHandler>();
            services.AddScoped<IRequestHandler<SearchWantedBooks, System.Linq.IQueryable<Book>>,
                CatalogQueryHandlers>();
            services.AddScoped<IRequestHandler<SearchUsers, System.Linq.IQueryable<AppUser>>, CatalogQueryHandlers>();
            services.AddScoped<IRequestHandler<SearchLibraryBooks, IQueryable<LibraryBook>>, CatalogQueryHandlers>();
            services.AddScoped<IRequestHandler<GetLibraryPage, LibraryPage>, LibraryPageHandler>();
            services.AddScoped<IRequestHandler<SearchActiveBooks, System.Linq.IQueryable<ActiveBook>>,
                CatalogQueryHandlers>();
            services.AddScoped<IRequestHandler<SearchFollowUsers, System.Linq.IQueryable<AppUser>>,
                CatalogQueryHandlers>();
            services.AddScoped<
                IRequestHandler<GetBookSummaries, IReadOnlyDictionary<BookSummaryKey, BookSummary>>,
                GetBookSummariesHandler>();
            services.AddScoped<IRequestHandler<GetUserSummaries, IReadOnlyDictionary<Guid, UserSummary>>,
                GetUserSummariesHandler>();

            services.Configure<DataProtectionTokenProviderOptions>(PasswordRecoveryTokenProvider.ProviderName, options =>
            {
                options.Name = PasswordRecoveryTokenProvider.ProviderName;
                options.TokenLifespan = TimeSpan.FromMinutes(30);
            });
            services.AddScoped<IUserValidator<AppUser>, ReaderIdentityValidator>();
            services.AddIdentity<AppUser, AppRole>(option =>
            {
                option.User.RequireUniqueEmail = true;
                option.Tokens.PasswordResetTokenProvider = PasswordRecoveryTokenProvider.ProviderName;
                option.User.AllowedUserNameCharacters += "Редакция";
                option.Password.RequireDigit = false;
                option.Password.RequiredLength = 12;
                option.Password.RequireUppercase = false;
                option.Password.RequireLowercase = false;
                option.Password.RequireNonAlphanumeric = false;
                option.Lockout.MaxFailedAccessAttempts = 5;
                option.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            }).AddUserStore<AppUserStore>().AddEntityFrameworkStores<BookActivityContext>().AddDefaultTokenProviders()
                .AddTokenProvider<PasswordRecoveryTokenProvider>(PasswordRecoveryTokenProvider.ProviderName);

            services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
            services.ConfigureApplicationCookie(options =>
            {
                options.Cookie.Name = "__Host-BookActivity.Session";
                options.Cookie.HttpOnly = true;
                options.Cookie.Path = "/";
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.None;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
                options.SlidingExpiration = false;
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = 401;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = 403;
                    return Task.CompletedTask;
                };
                options.Events.OnValidatePrincipal = async context =>
                {
                    var issued = context.Properties.IssuedUtc;
                    await SecurityStampValidator.ValidatePrincipalAsync(context);
                    context.Properties.IssuedUtc = issued;
                    context.ShouldRenew = false;

                    if (context.Principal?.Identity?.IsAuthenticated == true)
                    {
                        var manager = context.HttpContext.RequestServices.GetRequiredService<UserManager<AppUser>>();
                        var user = await manager.GetUserAsync(context.Principal);
                        if (user == null || await manager.IsLockedOutAsync(user))
                        {
                            context.RejectPrincipal();
                            return;
                        }

                        LoginSession.ValidateTelegram(context);
                    }
                };
            });

            ConfigureGraphQL(services);

            return services;
        }

        public void CreateDatabasesIfNotExist(IServiceScope serviceScope)
        {
            var context = serviceScope.ServiceProvider.GetRequiredService<BookActivityContext>();
            if (serviceScope.ServiceProvider.GetRequiredService<IHostEnvironment>().IsProduction())
            {
                if (context.Database.GetPendingMigrations().Any())
                {
                    throw new InvalidOperationException("Run --migrate before starting the Production API.");
                }
            }
            else
            {
                var newlyCreated = !context.Database.GetAppliedMigrations().Any();
                context.Database.Migrate();

                if (!newlyCreated)
                {
                    return;
                }
            }

            var initializer = serviceScope.ServiceProvider.GetService<IDbInitializer>();
            if (initializer != null)
            {
                var userManager = serviceScope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
                var roleManager = serviceScope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
                initializer.InitializeAsync(context, userManager, roleManager).Wait();
            }
        }

        private void ConfigureGraphQL(IServiceCollection services)
        {
            services.AddGraphQLServer()
                .AddApplicationService<ILogger<GraphQlErrorLoggingFilter>>()
                .AddApplicationService<IHttpContextAccessor>()
                .AddErrorFilter<GraphQlErrorLoggingFilter>()
                .ModifyRequestOptions(opt => opt.IncludeExceptionDetails = false)
                .ModifyCostOptions(opt => opt.MaxFieldCost = 10000)
                .AddQueryType(q => q.Name("Query"))
                .AddDataLoader<BookActivity.Infrastructure.Data.Graphql.UserSummaryDataLoader>()
                .AddDataLoader<BookActivity.Infrastructure.Data.Graphql.BookSummaryDataLoader>()
                .AddDataLoader<BookRatingDataLoader>()
                .AddDataLoader<PersonalCoverDataLoader>()
                .AddType<BookQuery>()
                .AddType<BookNoteQuery>()
                .AddType<BookActivity.Infrastructure.Data.Graphql.BookNoteType>()
                .AddType<QuoteQuery>()
                .AddType<ActiveBookQuery>()
                .AddType<BookActivity.Infrastructure.Data.Graphql.ActiveBookType>()
                .AddType<UserQuery>()
                .AddType<BookActivity.Infrastructure.Data.Graphql.PublicUserType>()
                .AddType<BookOpinionQuery>()
                .AddType<AuthorQuery>()
                .AddType<NotificationQuery>()
                .AddType<BookCategoryQuery>()
                .AddQueryableOffsetPagingProvider(defaultProvider: true)
                .AddOffsetPagingProvider<CatalogPagingProvider>(nameof(CatalogPagingProvider))
                .AddProjections()
                .AddFiltering(f => f.AddDefaults()
                    .Provider(new HotChocolate.Data.Filters.Expressions.QueryableFilterProvider(p => p
                        .AddFieldHandler(ctx => new BookActivity.Infrastructure.Data.Graphql.CaseInsensitiveContainsHandler(ctx.InputParser))
                        .AddDefaultFieldHandlers()))
                    .BindRuntimeType<AppUser, BookActivity.Infrastructure.Data.Graphql.PublicUserFilter>()
                    .BindRuntimeType<BookNote, BookActivity.Infrastructure.Data.Graphql.BookNoteFilter>()
                    .BindRuntimeType<ActiveBook, BookActivity.Infrastructure.Data.Graphql.ActiveBookFilter>())
                .AddSorting(s => s.AddDefaults()
                    .BindRuntimeType<AppUser, BookActivity.Infrastructure.Data.Graphql.PublicUserSort>()
                    .BindRuntimeType<BookNote, BookActivity.Infrastructure.Data.Graphql.BookNoteSort>()
                    .BindRuntimeType<ActiveBook, BookActivity.Infrastructure.Data.Graphql.ActiveBookSort>())
                .AddDataLoader<BookImageDataLoader>()
                .AddTypeExtension<FeedBookExtensions>()
                .AddTypeExtension<BookExtensions>()
                .AddTypeExtension<BookOpinionExtensions>()
                .AddTypeExtension<UserExtensions>();
        }

    }
}
