using HotChocolate.Data;
using HotChocolate.Data.Filters;
using HotChocolate.Data.Sorting;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Infrastructure.Data.Intefaces;
using BookActivity.Shared.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Bson.Serialization;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Driver.Linq;
using BookActivity.Infrastructure.Data.Graphql.Extensions;
using BookActivity.Infrastructure.Data.Graphql.Queries;
using BookActivity.Infrastructure.Data.Graphql;
using System.Collections.Generic;
using BookActivity.Domain.Interfaces;
using System;
using Serilog;
using HotChocolate.CostAnalysis;
using Microsoft.AspNetCore.Http;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Infrastructure.Data.Reader;
using MediatR;

namespace BookActivity.Infrastructure.Data
{
    public sealed class ModuleConfiguration : IModuleConfiguration
    {
        public IServiceCollection ConfigureDI(IServiceCollection services, IConfiguration configuration)
        {
            services.AddDbContext<BookActivityContext>();
            services.AddScoped<Outbox.OutboxDispatcher>();
            services.AddHostedService<DatabaseInitializationService>();
            services.AddHostedService<Outbox.OutboxWorker>();
            services.AddScoped<IDbContext>(provider => provider.GetRequiredService<BookActivityContext>());
            services.AddScoped<IRequestHandler<CreateReaderBook, ReaderFileResult>, ReaderFileHandler>();
            services.AddScoped<IRequestHandler<CreateCompletedBook, ReaderFileResult>, ReaderFileHandler>();
            services.AddScoped<IRequestHandler<UploadReaderFile, ReaderFileResult>, ReaderFileHandler>();
            services.AddScoped<IRequestHandler<DownloadReaderFile, ReaderFileResult>, ReaderFileHandler>();
            services.AddScoped<IRequestHandler<DeleteReaderFile, ReaderFileResult>, ReaderFileHandler>();
            services.AddScoped<IRequestHandler<SearchBooks, System.Linq.IQueryable<Book>>, CatalogQueryHandlers>();
            services.AddScoped<IRequestHandler<SearchWantedBooks, System.Linq.IQueryable<Book>>, CatalogQueryHandlers>();
            services.AddScoped<IRequestHandler<SearchUsers, System.Linq.IQueryable<AppUser>>, CatalogQueryHandlers>();
            services.AddScoped<IRequestHandler<SearchActiveBooks, System.Linq.IQueryable<ActiveBook>>, CatalogQueryHandlers>();
            services.AddScoped<IRequestHandler<SearchFollowUsers, System.Linq.IQueryable<AppUser>>, CatalogQueryHandlers>();
            services.AddScoped<IRequestHandler<GetBookSummaries, IReadOnlyDictionary<BookSummaryKey, BookSummary>>, GetBookSummariesHandler>();
            services.AddScoped<IRequestHandler<GetUserSummaries, IReadOnlyDictionary<Guid, UserSummary>>, GetUserSummariesHandler>();

            services.AddIdentity<AppUser, AppRole>(option =>
            {
                option.User.RequireUniqueEmail = true;
                option.Password.RequireDigit = false;
                option.Password.RequiredLength = 12;
                option.Password.RequireUppercase = false;
                option.Password.RequireLowercase = false;
                option.Password.RequireNonAlphanumeric = false;
                option.Lockout.MaxFailedAccessAttempts = 5;
                option.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            }).AddEntityFrameworkStores<BookActivityContext>().AddDefaultTokenProviders();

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
                    await SecurityStampValidator.ValidatePrincipalAsync(context);
                    if (context.Principal?.Identity?.IsAuthenticated == true)
                    {
                        var manager = context.HttpContext.RequestServices.GetRequiredService<UserManager<AppUser>>();
                        var user = await manager.GetUserAsync(context.Principal);
                        if (user == null || await manager.IsLockedOutAsync(user))
                            context.RejectPrincipal();
                    }
                    // Refresh claims without extending the explicitly bounded session lifetime.
                    context.ShouldRenew = false;
                };
            });

            ConfigureMongoDb(services, configuration);
            ConfigureGraphQL(services);

            return services;
        }

        public void CreateDatabasesIfNotExist(IServiceScope serviceScope)
        {
            var context = serviceScope.ServiceProvider.GetRequiredService<IDbContext>() as DbContext;
            var dbCreated = context.Database.EnsureCreated();
            SchemaMigrations.ApplyAsync((BookActivityContext)context).GetAwaiter().GetResult();

            if (dbCreated && context is BookActivityContext)
            {
                var initializer = serviceScope.ServiceProvider.GetService<IDbInitializer>();
                if (initializer != null)
                {
                    var userManger = serviceScope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
                    var roleManager = serviceScope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();

                    initializer.InitializeAsync(context as BookActivityContext, userManger, roleManager).Wait();
                }
            }
        }

        private void ConfigureGraphQL(IServiceCollection services)
        {
            services.AddGraphQLServer()
                .ModifyRequestOptions(opt => opt.IncludeExceptionDetails = false)
                .ModifyCostOptions(opt => opt.MaxFieldCost = 10000)
                .AddQueryType(q => q.Name("Query"))
                .AddDataLoader<BookActivity.Infrastructure.Data.Graphql.UserSummaryDataLoader>()
                .AddDataLoader<BookActivity.Infrastructure.Data.Graphql.BookSummaryDataLoader>()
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
                .AddProjections()
                .AddFiltering(f => f.AddDefaults()
                    .BindRuntimeType<AppUser, BookActivity.Infrastructure.Data.Graphql.PublicUserFilter>()
                    .BindRuntimeType<BookNote, BookActivity.Infrastructure.Data.Graphql.BookNoteFilter>()
                    .BindRuntimeType<ActiveBook, BookActivity.Infrastructure.Data.Graphql.ActiveBookFilter>())
                .AddSorting(s => s.AddDefaults()
                    .BindRuntimeType<AppUser, BookActivity.Infrastructure.Data.Graphql.PublicUserSort>()
                    .BindRuntimeType<BookNote, BookActivity.Infrastructure.Data.Graphql.BookNoteSort>()
                    .BindRuntimeType<ActiveBook, BookActivity.Infrastructure.Data.Graphql.ActiveBookSort>())
                .AddTypeExtension<BookExtensions>()
                .AddTypeExtension<BookOpinionExtensions>()
                .AddTypeExtension<UserExtensions>();
        }

        private void ConfigureMongoDb(IServiceCollection services, IConfiguration configuration)
        {
            var connectionString = configuration.GetConnectionString("EventStoreConnection");
            MongoClientSettings settings = MongoClientSettings.FromConnectionString(connectionString);

            services.AddSingleton(new MongoClient(settings).GetDatabase("BookActivityEvent"));

            ObjectSerializer objectSerializer = new(type => ObjectSerializer.DefaultAllowedTypes(type) || type.FullName.Contains(nameof(BookActivity)));
            TryRegisterBsonSerializer(objectSerializer);

            GuidSerializer guidSerializer = new(BsonType.String);
            TryRegisterBsonSerializer(guidSerializer);

            DateTimeSerializer dateTimeSerializer = new(BsonType.DateTime);
            TryRegisterBsonSerializer(dateTimeSerializer);

            ConventionPack conventionPack = new() { new IgnoreExtraElementsConvention(true) };
            ConventionRegistry.Register("IgnoreExtraElements", conventionPack, type => true);
        }

        private void TryRegisterBsonSerializer<T>(IBsonSerializer<T> serializer)
        {
            try
            {
                BsonSerializer.TryRegisterSerializer(serializer);
            }
            catch { }
        }
    }
}
