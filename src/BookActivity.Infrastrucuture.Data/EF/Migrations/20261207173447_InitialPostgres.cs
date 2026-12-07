using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class InitialPostgres : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "authors",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FirstName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Surname = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_authors", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "books",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: false),
                    ImageData = table.Column<byte[]>(type: "bytea", nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_books", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "categories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_categories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MessageType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Payload = table.Column<string>(type: "text", nullable: false),
                    StreamKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outbox_messages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "roles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NormalizedName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_roles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IsDemo = table.Column<bool>(type: "boolean", nullable: false),
                    AvatarImage = table.Column<byte[]>(type: "bytea", nullable: true),
                    Description = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NormalizedUserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    EmailConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    PasswordHash = table.Column<string>(type: "text", nullable: true),
                    SecurityStamp = table.Column<string>(type: "text", nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "text", nullable: true),
                    PhoneNumber = table.Column<string>(type: "text", nullable: true),
                    PhoneNumberConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    TwoFactorEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    LockoutEnd = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LockoutEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    AccessFailedCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "book_author",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BookId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_author", x => x.Id);
                    table.ForeignKey(
                        name: "FK_book_author_authors_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "authors",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_book_author_books_BookId",
                        column: x => x.BookId,
                        principalTable: "books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "book_category",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BookId = table.Column<Guid>(type: "uuid", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_category", x => x.Id);
                    table.ForeignKey(
                        name: "FK_book_category_books_BookId",
                        column: x => x.BookId,
                        principalTable: "books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_book_category_categories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "role_claims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClaimType = table.Column<string>(type: "text", nullable: true),
                    ClaimValue = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_role_claims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_role_claims_roles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "active_books",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ReadingFraction = table.Column<double>(type: "double precision", nullable: false),
                    ProgressRestorePending = table.Column<bool>(type: "boolean", nullable: false),
                    BookId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_active_books", x => x.Id);
                    table.ForeignKey(
                        name: "FK_active_books_books_BookId",
                        column: x => x.BookId,
                        principalTable: "books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_active_books_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "book_opinions",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    BookId = table.Column<Guid>(type: "uuid", nullable: false),
                    Grade = table.Column<float>(type: "real", nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_opinions", x => new { x.BookId, x.UserId });
                    table.CheckConstraint("CK_BookOpinions_Grade", "\"Grade\" >= 0 AND \"Grade\" <= 5");
                    table.ForeignKey(
                        name: "FK_book_opinions_books_BookId",
                        column: x => x.BookId,
                        principalTable: "books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_book_opinions_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "feed_sessions",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LastActivity = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feed_sessions", x => new { x.UserId, x.Id });
                    table.ForeignKey(
                        name: "FK_feed_sessions_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "feed_views",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemType = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feed_views", x => new { x.UserId, x.ItemType, x.ItemId });
                    table.ForeignKey(
                        name: "FK_feed_views_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    ToUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notifications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_notifications_users_FromUserId",
                        column: x => x.FromUserId,
                        principalTable: "users",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_notifications_users_ToUserId",
                        column: x => x.ToUserId,
                        principalTable: "users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "posts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Content = table.Column<string>(type: "character varying(30000)", maxLength: 30000, nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_posts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_posts_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "subscriptions",
                columns: table => new
                {
                    UserIdWhoSubscribed = table.Column<Guid>(type: "uuid", nullable: false),
                    SubscribedUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_subscriptions", x => new { x.SubscribedUserId, x.UserIdWhoSubscribed });
                    table.ForeignKey(
                        name: "FK_subscriptions_users_SubscribedUserId",
                        column: x => x.SubscribedUserId,
                        principalTable: "users",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_subscriptions_users_UserIdWhoSubscribed",
                        column: x => x.UserIdWhoSubscribed,
                        principalTable: "users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "user_claims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClaimType = table.Column<string>(type: "text", nullable: true),
                    ClaimValue = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_claims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_user_claims_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_favorite_categories",
                columns: table => new
                {
                    AppUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    FavoriteCategoriesId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_favorite_categories", x => new { x.AppUserId, x.FavoriteCategoriesId });
                    table.ForeignKey(
                        name: "FK_user_favorite_categories_categories_FavoriteCategoriesId",
                        column: x => x.FavoriteCategoriesId,
                        principalTable: "categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_user_favorite_categories_users_AppUserId",
                        column: x => x.AppUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_roles",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_roles", x => new { x.UserId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_user_roles_roles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_user_roles_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "wanted_books",
                columns: table => new
                {
                    BookId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_wanted_books", x => new { x.BookId, x.UserId });
                    table.ForeignKey(
                        name: "FK_wanted_books_books_BookId",
                        column: x => x.BookId,
                        principalTable: "books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_wanted_books_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "book_notes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IsQuote = table.Column<bool>(type: "boolean", nullable: false),
                    QuoteFileVersion = table.Column<Guid>(type: "uuid", nullable: true),
                    QuoteLocation = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    Note = table.Column<string>(type: "character varying(3000)", maxLength: 3000, nullable: false),
                    ActiveBookId = table.Column<Guid>(type: "uuid", nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_notes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_book_notes_active_books_ActiveBookId",
                        column: x => x.ActiveBookId,
                        principalTable: "active_books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reader_files",
                columns: table => new
                {
                    ActiveBookId = table.Column<Guid>(type: "uuid", nullable: false),
                    PageCount = table.Column<int>(type: "integer", nullable: true),
                    Version = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Content = table.Column<byte[]>(type: "bytea", nullable: false),
                    Position = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    PositionVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reader_files", x => x.ActiveBookId);
                    table.ForeignKey(
                        name: "FK_reader_files_active_books_ActiveBookId",
                        column: x => x.ActiveBookId,
                        principalTable: "active_books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reader_notes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ActiveBookId = table.Column<Guid>(type: "uuid", nullable: false),
                    Text = table.Column<string>(type: "character varying(30000)", maxLength: 30000, nullable: false),
                    FileVersion = table.Column<Guid>(type: "uuid", nullable: true),
                    Position = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reader_notes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_reader_notes_active_books_ActiveBookId",
                        column: x => x.ActiveBookId,
                        principalTable: "active_books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reading_events",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ActiveBookId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    BookId = table.Column<Guid>(type: "uuid", nullable: false),
                    Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ProgressDelta = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reading_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_reading_events_active_books_ActiveBookId",
                        column: x => x.ActiveBookId,
                        principalTable: "active_books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "book_opinion_dislikes",
                columns: table => new
                {
                    BookId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserIdOpinion = table.Column<Guid>(type: "uuid", nullable: false),
                    UserIdWhoDislike = table.Column<Guid>(type: "uuid", nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_opinion_dislikes", x => new { x.UserIdWhoDislike, x.BookId, x.UserIdOpinion });
                    table.ForeignKey(
                        name: "FK_book_opinion_dislikes_book_opinions_BookId_UserIdOpinion",
                        columns: x => new { x.BookId, x.UserIdOpinion },
                        principalTable: "book_opinions",
                        principalColumns: new[] { "BookId", "UserId" });
                    table.ForeignKey(
                        name: "FK_book_opinion_dislikes_users_UserIdWhoDislike",
                        column: x => x.UserIdWhoDislike,
                        principalTable: "users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "book_opinion_likes",
                columns: table => new
                {
                    BookId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserIdOpinion = table.Column<Guid>(type: "uuid", nullable: false),
                    UserIdWhoLike = table.Column<Guid>(type: "uuid", nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_opinion_likes", x => new { x.UserIdWhoLike, x.BookId, x.UserIdOpinion });
                    table.ForeignKey(
                        name: "FK_book_opinion_likes_book_opinions_BookId_UserIdOpinion",
                        columns: x => new { x.BookId, x.UserIdOpinion },
                        principalTable: "book_opinions",
                        principalColumns: new[] { "BookId", "UserId" });
                    table.ForeignKey(
                        name: "FK_book_opinion_likes_users_UserIdWhoLike",
                        column: x => x.UserIdWhoLike,
                        principalTable: "users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "feed_deliveries",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemType = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feed_deliveries", x => new { x.UserId, x.SessionId, x.ItemType, x.ItemId });
                    table.ForeignKey(
                        name: "FK_feed_deliveries_feed_sessions_UserId_SessionId",
                        columns: x => new { x.UserId, x.SessionId },
                        principalTable: "feed_sessions",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_books",
                columns: table => new
                {
                    PostId = table.Column<Guid>(type: "uuid", nullable: false),
                    BookId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_books", x => new { x.PostId, x.BookId });
                    table.ForeignKey(
                        name: "FK_post_books_books_BookId",
                        column: x => x.BookId,
                        principalTable: "books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_post_books_posts_PostId",
                        column: x => x.PostId,
                        principalTable: "posts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_comments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PostId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_comments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_comments_post_comments_ParentId",
                        column: x => x.ParentId,
                        principalTable: "post_comments",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_post_comments_posts_PostId",
                        column: x => x.PostId,
                        principalTable: "posts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_post_comments_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_likes",
                columns: table => new
                {
                    PostId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_likes", x => new { x.PostId, x.UserId });
                    table.ForeignKey(
                        name: "FK_post_likes_posts_PostId",
                        column: x => x.PostId,
                        principalTable: "posts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_post_likes_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "book_note_likes",
                columns: table => new
                {
                    BookNoteId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserIdWhoLike = table.Column<Guid>(type: "uuid", nullable: false),
                    TimeOfCreation = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeOfUpdate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_note_likes", x => new { x.UserIdWhoLike, x.BookNoteId });
                    table.ForeignKey(
                        name: "FK_book_note_likes_book_notes_BookNoteId",
                        column: x => x.BookNoteId,
                        principalTable: "book_notes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_book_note_likes_users_UserIdWhoLike",
                        column: x => x.UserIdWhoLike,
                        principalTable: "users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "post_comment_likes",
                columns: table => new
                {
                    CommentId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_comment_likes", x => new { x.CommentId, x.UserId });
                    table.ForeignKey(
                        name: "FK_post_comment_likes_post_comments_CommentId",
                        column: x => x.CommentId,
                        principalTable: "post_comments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_post_comment_likes_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_active_books_BookId",
                table: "active_books",
                column: "BookId");

            migrationBuilder.CreateIndex(
                name: "IX_active_books_UserId",
                table: "active_books",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_book_author_AuthorId",
                table: "book_author",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_book_author_BookId",
                table: "book_author",
                column: "BookId");

            migrationBuilder.CreateIndex(
                name: "IX_book_category_BookId",
                table: "book_category",
                column: "BookId");

            migrationBuilder.CreateIndex(
                name: "IX_book_category_CategoryId",
                table: "book_category",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_book_note_likes_BookNoteId",
                table: "book_note_likes",
                column: "BookNoteId");

            migrationBuilder.CreateIndex(
                name: "IX_book_notes_ActiveBookId",
                table: "book_notes",
                column: "ActiveBookId");

            migrationBuilder.CreateIndex(
                name: "IX_book_opinion_dislikes_BookId_UserIdOpinion",
                table: "book_opinion_dislikes",
                columns: new[] { "BookId", "UserIdOpinion" });

            migrationBuilder.CreateIndex(
                name: "IX_book_opinion_likes_BookId_UserIdOpinion",
                table: "book_opinion_likes",
                columns: new[] { "BookId", "UserIdOpinion" });

            migrationBuilder.CreateIndex(
                name: "IX_book_opinions_Id",
                table: "book_opinions",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_book_opinions_UserId",
                table: "book_opinions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_books_Title",
                table: "books",
                column: "Title",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_categories_Title",
                table: "categories",
                column: "Title",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_feed_sessions_LastActivity",
                table: "feed_sessions",
                column: "LastActivity");

            migrationBuilder.CreateIndex(
                name: "IX_notifications_FromUserId",
                table: "notifications",
                column: "FromUserId");

            migrationBuilder.CreateIndex(
                name: "IX_notifications_ToUserId",
                table: "notifications",
                column: "ToUserId");

            migrationBuilder.CreateIndex(
                name: "IX_outbox_messages_StreamKey_Id",
                table: "outbox_messages",
                columns: new[] { "StreamKey", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_post_books_BookId",
                table: "post_books",
                column: "BookId");

            migrationBuilder.CreateIndex(
                name: "IX_post_comment_likes_UserId",
                table: "post_comment_likes",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_post_comments_ParentId",
                table: "post_comments",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_post_comments_PostId",
                table: "post_comments",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_post_comments_UserId",
                table: "post_comments",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_post_likes_UserId",
                table: "post_likes",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_posts_UserId",
                table: "posts",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_reader_notes_ActiveBookId",
                table: "reader_notes",
                column: "ActiveBookId");

            migrationBuilder.CreateIndex(
                name: "IX_reading_events_ActiveBookId",
                table: "reading_events",
                column: "ActiveBookId");

            migrationBuilder.CreateIndex(
                name: "IX_reading_events_UserId_Timestamp",
                table: "reading_events",
                columns: new[] { "UserId", "Timestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_role_claims_RoleId",
                table: "role_claims",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "RoleNameIndex",
                table: "roles",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_subscriptions_UserIdWhoSubscribed",
                table: "subscriptions",
                column: "UserIdWhoSubscribed");

            migrationBuilder.CreateIndex(
                name: "IX_user_claims_UserId",
                table: "user_claims",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_user_favorite_categories_FavoriteCategoriesId",
                table: "user_favorite_categories",
                column: "FavoriteCategoriesId");

            migrationBuilder.CreateIndex(
                name: "IX_user_roles_RoleId",
                table: "user_roles",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                table: "users",
                column: "NormalizedEmail");

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "users",
                column: "NormalizedUserName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_wanted_books_UserId",
                table: "wanted_books",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "book_author");

            migrationBuilder.DropTable(
                name: "book_category");

            migrationBuilder.DropTable(
                name: "book_note_likes");

            migrationBuilder.DropTable(
                name: "book_opinion_dislikes");

            migrationBuilder.DropTable(
                name: "book_opinion_likes");

            migrationBuilder.DropTable(
                name: "feed_deliveries");

            migrationBuilder.DropTable(
                name: "feed_views");

            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "outbox_messages");

            migrationBuilder.DropTable(
                name: "post_books");

            migrationBuilder.DropTable(
                name: "post_comment_likes");

            migrationBuilder.DropTable(
                name: "post_likes");

            migrationBuilder.DropTable(
                name: "reader_files");

            migrationBuilder.DropTable(
                name: "reader_notes");

            migrationBuilder.DropTable(
                name: "reading_events");

            migrationBuilder.DropTable(
                name: "role_claims");

            migrationBuilder.DropTable(
                name: "subscriptions");

            migrationBuilder.DropTable(
                name: "user_claims");

            migrationBuilder.DropTable(
                name: "user_favorite_categories");

            migrationBuilder.DropTable(
                name: "user_roles");

            migrationBuilder.DropTable(
                name: "wanted_books");

            migrationBuilder.DropTable(
                name: "authors");

            migrationBuilder.DropTable(
                name: "book_notes");

            migrationBuilder.DropTable(
                name: "book_opinions");

            migrationBuilder.DropTable(
                name: "feed_sessions");

            migrationBuilder.DropTable(
                name: "post_comments");

            migrationBuilder.DropTable(
                name: "categories");

            migrationBuilder.DropTable(
                name: "roles");

            migrationBuilder.DropTable(
                name: "active_books");

            migrationBuilder.DropTable(
                name: "posts");

            migrationBuilder.DropTable(
                name: "books");

            migrationBuilder.DropTable(
                name: "users");
        }
    }
}
