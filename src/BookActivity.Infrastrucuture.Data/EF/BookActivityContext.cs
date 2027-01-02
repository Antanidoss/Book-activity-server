using BookActivity.Domain.Cache;
using BookActivity.Domain.Models;
using BookActivity.Domain.Dna;
using BookActivity.Domain.Achievements;
using System.Collections.Generic;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Threading;
using BookActivity.Domain.Interfaces;
using BookActivity.Infrastructure.Data.EF.Configuration;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;
using BookActivity.Domain.Core;
using FluentValidation.Results;
using Microsoft.Extensions.Configuration;
using BookActivity.Shared.Extensions;

namespace BookActivity.Infrastructure.Data.EF
{
    public sealed class BookActivityContext : IdentityDbContext<AppUser, AppRole, Guid>, IDbContext, IDataProtectionKeyContext
    {
        public DbSet<DataProtectionKey> DataProtectionKeys
        {
            get; set;
        }

        public DbSet<Story> Stories => Set<Story>();

        public DbSet<StoryRead> StoryReads => Set<StoryRead>();

        public DbSet<TelegramPreferences> TelegramPreferences => Set<TelegramPreferences>();
        public DbSet<BookAnalysis> BookAnalyses => Set<BookAnalysis>();
        public DbSet<BookTag> BookTags => Set<BookTag>();
        public DbSet<BookImpression> BookImpressions => Set<BookImpression>();
        public DbSet<DnaUsage> DnaUsage => Set<DnaUsage>();

        public DbSet<AchievementProfile> AchievementProfiles
        {
            get; set;
        }

        public DbSet<PostComment> PostComments

        {

            get; set;

        }
        public DbSet<PostCommentLike> PostCommentLikes
        {
            get; set;
        }
        public DbSet<PostLike> PostLikes
        {
            get; set;
        }
        public DbSet<PostImage> PostImages
        {
            get; set;
        }

        public DbSet<PostBook> PostBooks
        {
            get; set;
        }
        public DbSet<Post> Posts
        {
            get; set;
        }
        public DbSet<FeedView> FeedViews
        {
            get; set;
        }
        public DbSet<FeedDelivery> FeedDeliveries
        {
            get; set;
        }
        public DbSet<FeedSession> FeedSessions
        {
            get; set;
        }

        public DbSet<BookReading> BookReadings
        {
            get; set;
        }

        public DbSet<GoalCompletion> GoalCompletions => Set<GoalCompletion>();

        public DbSet<ReadingGoal> ReadingGoals
        {
            get; set;
        }

        public DbSet<ReadingSession> ReadingSessions
        {
            get; set;
        }

        public DbSet<PersonalBookCover> PersonalBookCovers
        {
            get; set;
        }

        public DbSet<LibraryPlan> LibraryPlans
        {
            get; set;
        }

        public DbSet<BookShelf> BookShelves
        {
            get; set;
        }

        public DbSet<BookShelfItem> BookShelfItems
        {
            get; set;
        }

        public DbSet<ReadingEvent> ReadingEvents
        {
            get; set;
        }

        public DbSet<OutboxMessage> OutboxMessages
        {
            get; set;
        }
        public DbSet<EmailChallenge> EmailChallenges
        {
            get; set;
        }

        public DbSet<BookRequest> BookRequests
        {
            get; set;
        }

        public DbSet<Book> Books
        {
            get; set;
        }
        public DbSet<OpenLibraryRecord> OpenLibraryRecords
        {
            get; set;
        }
        public DbSet<OpenLibraryImportState> OpenLibraryImportStates
        {
            get; set;
        }
        public DbSet<OpenLibrarySkippedWork> OpenLibrarySkippedWorks
        {
            get; set;
        }
        public DbSet<PublicEdition> PublicEditions
        {
            get; set;
        }

        public DbSet<ReaderFile> ReaderFiles
        {
            get; set;
        }
        public DbSet<ReaderNote> ReaderNotes
        {
            get; set;
        }
        public DbSet<ActiveBook> ActiveBooks
        {
            get; set;
        }
        public DbSet<Category> Categories
        {
            get; set;
        }
        public DbSet<Author> Authors
        {
            get; set;
        }
        public DbSet<BookOpinion> BookOpinions
        {
            get; set;
        }
        public DbSet<BookNote> BookNotes
        {
            get; set;
        }
        public DbSet<Notification> Notifications
        {
            get; set;
        }
        public DbSet<Subscription> Subscriptions
        {
            get; set;
        }
        public DbSet<BookNoteLike> BookNoteLikes
        {
            get; set;
        }
        public DbSet<BookOpinionLike> BookOpinionLikes
        {
            get; set;
        }
        public DbSet<BookOpinionDislike> BookOpinionDislikes
        {
            get; set;
        }

        private readonly IMediatorHandler _mediatorHandler;
        private readonly IConfiguration _configuration;

        private readonly CatalogInvalidation _invalidation;
        private readonly CatalogCache _cache;

        public BookActivityContext(IMediatorHandler mediatorHandler, IConfiguration configuration,
            CatalogCache cache = null) : base()
        {
            _cache = cache;
            if (cache != null)
            {
                _invalidation = new CatalogInvalidation(cache);
            }

            _mediatorHandler = mediatorHandler;
            _configuration = configuration;
        }

        public async Task SaveCommandChangesAsync(CancellationToken cancellationToken = default)
        {
            var entities = ChangeTracker.Entries<BaseEntity>()
                .Where(e => e.State != EntityState.Unchanged && e.Entity.DomainEvents?.Count > 0)
                .Select(e => e.Entity).ToArray();
            var events = entities.SelectMany(e => e.DomainEvents).ToArray();

            async Task SaveAsync()
            {
                // Handlers only prepare SQL rows; external delivery belongs to the outbox worker.
                await _mediatorHandler.PublishEventsAsync(events, cancellationToken);
                await SaveChangesAsync(cancellationToken);
            }

            if (Database.CurrentTransaction != null)
                await SaveAsync();
            else
            {
                await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
                await SaveAsync();
                await transaction.CommitAsync(cancellationToken);
            }

            foreach (var entity in entities)
                entity.ClearDomainEvents();
        }

        public override int SaveChanges()
        {
            UpdateCreationAndUpdateTime();

            _invalidation?.Capture(this);
            var count = base.SaveChanges();
            _invalidation?.Flush(null);
            return count;
        }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            UpdateCreationAndUpdateTime();

            _invalidation?.Capture(this);
            var count = await base.SaveChangesAsync(cancellationToken);
            _invalidation?.Flush(null);
            return count;
        }

        public Task<List<AchievementContribution>> ReadAchievementContributionsAsync(Guid userId, string activity,
            int maxThreshold, CancellationToken ct) =>
            Database.SqlQuery<AchievementContribution>($"""
            SELECT "Metric", "TargetId" FROM (
                SELECT ids.*, row_number() OVER (PARTITION BY "Metric" ORDER BY "TargetId") AS ordinal
                FROM (
                    SELECT DISTINCT "Metric", "TargetId" FROM achievement_activity
                    WHERE "UserId" = {userId} AND ({activity}::text IS NULL OR "Activity" = {activity})
                ) ids
            ) ranked WHERE ordinal <= {maxThreshold}
            """).ToListAsync(ct);

        public Task<int> RecordStoryReadAsync(Guid storyId, Guid userId, StoryProgress progress, DateTime now,
            CancellationToken ct) =>
            Database.ExecuteSqlAsync($"""
                INSERT INTO story_reads ("StoryId", "UserId", "Progress")
                SELECT "Id", {userId}, {(int)progress} FROM stories
                WHERE "Id" = {storyId} AND "StartsAt" <= {now}
                    AND ({progress != StoryProgress.Clicked} OR "Target" <> 0)
                ON CONFLICT ("StoryId", "UserId") DO UPDATE
                SET "Progress" = GREATEST(story_reads."Progress", EXCLUDED."Progress")
                """, ct);

        public Task<int> DeleteLoginAsync(Guid userId, string provider, string key, CancellationToken ct) =>
            provider == "Telegram"
                ? Database.ExecuteSqlAsync(
                    $"DELETE FROM public.telegram_logins WHERE \"UserId\" = {userId} AND \"ProviderKey\" = {key}", ct)
                : Database.ExecuteSqlAsync($"""
                    DELETE FROM public.oauth_logins WHERE "UserId" = {userId}
                    AND "LoginProvider" = {provider} AND "ProviderKey" = {key}
                    """, ct);

        public Task AcquireLockAsync(string resource, CancellationToken cancellationToken = default) =>
            DatabaseLock.AcquireAsync(this, resource, cancellationToken);

        public Task<IDbContextTransaction> BeginReadSnapshotAsync(CancellationToken cancellationToken) =>
            Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken);

        public void InvalidateAfterCommit(CatalogPart part, Guid userId) =>
            _invalidation?.Schedule(Database.CurrentTransaction?.TransactionId, part, userId);

        public void InvalidateBookDetails(Guid bookId)
        {
            _cache?.Remove(CatalogPart.Details, bookId);
            _cache?.Remove(CatalogPart.Tags, bookId);
            _cache?.Remove(CatalogPart.TagSuggestions, Guid.Empty);
            _cache?.Remove(CatalogPart.BookCount, Guid.Empty);
        }

        public void ClearChangeTracker()
        {
            ChangeTracker.Clear();
        }

        public bool IsBookTitleConflict(DbUpdateException exception) =>
            exception.InnerException is Npgsql.PostgresException
            {
                SqlState: Npgsql.PostgresErrorCodes.UniqueViolation,
                ConstraintName: "IX_books_Title"
            };

        public bool IsMissingBookSelection(DbUpdateException exception) =>
            exception.InnerException is Npgsql.PostgresException
            {
                SqlState: Npgsql.PostgresErrorCodes.ForeignKeyViolation,
                ConstraintName: "FK_book_author_authors_AuthorId" or "FK_book_category_categories_CategoryId"
            };

        // PostgreSQL pg_c_utf8 uppercases dotless i, while ToUpperInvariant preserves it.
        public static string CatalogKey(string value) => value.Replace('ı', 'I').ToUpperInvariant();

        protected override void OnModelCreating(ModelBuilder builder)
        {
            builder.HasPostgresExtension("pg_trgm");
            builder.HasDbFunction(() => SHA256.HashData(Array.Empty<byte>())).HasName("sha256").IsBuiltIn();
            builder.Entity<Post>().HasIndex(p => new { p.TimeOfCreation, p.Id }).IsDescending(true, false);
            builder.Entity<BookOpinion>().HasIndex(o => new { o.TimeOfCreation, o.Id }).IsDescending(true, false);
            builder.Entity<BookNote>().HasIndex(n => new { n.TimeOfCreation, n.Id })
                .IsDescending(true, false).HasFilter("\"IsQuote\"");
            builder.Entity<Notification>().HasIndex(n => new { n.ToUserId, n.TimeOfCreation, n.Id })
                .IsDescending(false, true, false);

            builder.Entity<ActiveBook>().HasIndex(b => new { b.BookId, b.UserId });
            builder.Entity<Book>().HasIndex(b => new { b.TimeOfCreation, b.Id }).IsDescending(true, false);
            // Use Unicode simple case mapping even when the database locale is C.
            builder.Entity<Book>().Property<string>("TitleKey")
                .HasComputedColumnSql("upper(\"Title\" COLLATE \"pg_c_utf8\")", stored: true);
            builder.Entity<Author>().Property<string>("NameKey")
                .HasComputedColumnSql("upper((\"FirstName\" || ' ' || \"Surname\") COLLATE \"pg_c_utf8\")", stored: true);
            builder.Entity<Author>().Property<string>("OriginalNameKey")
                .HasComputedColumnSql("upper(\"OriginalName\" COLLATE \"pg_c_utf8\")", stored: true);
            builder.Entity<Book>().HasIndex("TitleKey").HasMethod("gin").HasOperators("gin_trgm_ops");
            builder.Entity<Author>().HasIndex("NameKey").HasMethod("gin").HasOperators("gin_trgm_ops");
            builder.Entity<Author>().HasIndex("OriginalNameKey").HasMethod("gin").HasOperators("gin_trgm_ops");
            // Exact import batches otherwise recheck every trigram match for each title and name.
            builder.Entity<Book>().HasIndex(["TitleKey"], "IX_books_TitleKey_Exact");
            builder.Entity<Author>().HasIndex(["NameKey"], "IX_authors_NameKey_Exact");
            builder.Entity<Author>().HasIndex(["OriginalNameKey"], "IX_authors_OriginalNameKey_Exact");

            builder.Entity<BookAnalysis>().HasKey(a => a.BookId);
            builder.Entity<BookAnalysis>().HasOne(a => a.Book).WithOne()
                .HasForeignKey<BookAnalysis>(a => a.BookId).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<BookAnalysis>().Property(a => a.Scores).IsRequired();
            builder.Entity<BookAnalysis>().Property(a => a.Reasons).IsRequired();
            builder.Entity<BookAnalysis>().Property(a => a.RetryAfter).IsConcurrencyToken();
            builder.Entity<BookAnalysis>().HasIndex(a => a.TagKeys).HasMethod("gin");
            builder.Entity<BookAnalysis>().HasIndex(a => a.Formats).HasMethod("gin");
            builder.Entity<BookTag>().HasKey(t => t.Key);
            builder.Entity<BookTag>().Property(t => t.Key).HasMaxLength(BookTag.MaxLength);
            builder.Entity<BookTag>().Property(t => t.Name).HasMaxLength(BookTag.MaxLength).IsRequired();
            builder.Entity<BookImpression>().HasKey(i => i.ActiveBookId);
            builder.Entity<BookImpression>().HasOne<ActiveBook>().WithOne()
                .HasForeignKey<BookImpression>(i => i.ActiveBookId).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<BookImpression>().Property(i => i.Liked).IsRequired();
            builder.Entity<DnaUsage>().HasKey(u => u.Day);

            builder.Entity<EmailChallenge>().HasIndex(x => x.SentAt);

            var stories = builder.Entity<Story>();
            stories.Property(s => s.Title).HasMaxLength(Story.MaxTitleLength).IsRequired();
            stories.Property(s => s.SlidesJson).IsRequired();
            stories.HasIndex(s => s.StartsAt);

            var reads = builder.Entity<StoryRead>();
            reads.HasKey(r => new { r.StoryId, r.UserId });
            reads.HasOne<Story>().WithMany().HasForeignKey(r => r.StoryId);
            reads.HasOne<AppUser>().WithMany().HasForeignKey(r => r.UserId);

            var requests = builder.Entity<BookRequest>();
            requests.HasOne<AppUser>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            requests.Property(r => r.Title).HasMaxLength(Book.MaxTitleLength);
            requests.Property(r => r.Author).HasMaxLength(BookRequest.MaxAuthorLength);
            requests.Property(r => r.Isbn).HasMaxLength(17);
            requests.HasIndex(r => new { r.SubmittedAt, r.Id });

            builder.Entity<TelegramPreferences>().HasKey(p => p.UserId);
            builder.Entity<TelegramPreferences>().HasOne<AppUser>().WithOne()
                .HasForeignKey<TelegramPreferences>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<AchievementProfile>().HasKey(p => p.UserId);
            builder.Entity<AchievementProfile>().HasOne<AppUser>().WithOne().HasForeignKey<AchievementProfile>(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.Entity<AchievementProfile>().Property(p => p.ContributionIds).HasColumnType("jsonb").IsRequired();
            builder.Entity<AchievementProfile>().Property(p => p.EarnedIds).IsRequired();
            builder.Entity<AchievementProfile>().Property(p => p.FeaturedIds).IsRequired(false);
            builder.Entity<OpenLibraryRecord>().HasKey(x => x.WorkKey);
            builder.Entity<OpenLibraryRecord>().Property(x => x.WorkKey).HasMaxLength(OpenLibraryRecord.MaxKeyLength);
            builder.Entity<OpenLibraryRecord>().Property(x => x.EditionKey).HasMaxLength(OpenLibraryRecord.MaxKeyLength);
            builder.Entity<OpenLibraryRecord>().HasIndex(x => x.BookId).IsUnique();
            builder.Entity<OpenLibraryRecord>().HasOne<Book>().WithMany().HasForeignKey(x => x.BookId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.Entity<OpenLibraryRecord>().Property(x => x.SourceTitle).HasMaxLength(Book.MaxTitleLength).IsRequired();
            builder.Entity<OpenLibraryRecord>().Property(x => x.TranslationOriginal).HasMaxLength(Book.MaxDescriptionLength);
            builder.Entity<OpenLibraryRecord>().Property(x => x.SourceDescription).HasMaxLength(Book.MaxDescriptionLength).IsRequired();
            builder.Entity<OpenLibraryManualRun>().HasKey(x => x.JobId);
            builder.Entity<OpenLibraryImportState>().HasKey(x => x.Id);
            builder.Entity<OpenLibrarySkippedWork>().HasKey(x => x.WorkKey);
            builder.Entity<OpenLibrarySkippedWork>().Property(x => x.WorkKey).HasMaxLength(OpenLibraryRecord.MaxKeyLength);
            builder.Entity<PostCommentLike>().HasKey(l => new { l.CommentId, l.UserId });
            builder.Entity<PostCommentLike>().HasOne<PostComment>().WithMany().HasForeignKey(l => l.CommentId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.Entity<PostCommentLike>().HasOne<AppUser>().WithMany().HasForeignKey(l => l.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.Entity<PostLike>().HasKey(l => new { l.PostId, l.UserId });
            builder.Entity<PostLike>().HasOne<Post>().WithMany().HasForeignKey(l => l.PostId).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<PostLike>().HasOne<AppUser>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<PostComment>().Property(c => c.Text).HasMaxLength(2000).IsRequired();
            builder.Entity<PostComment>().HasOne(c => c.Post).WithMany().HasForeignKey(c => c.PostId).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<PostComment>().HasOne(c => c.User).WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<PostComment>().HasOne(c => c.Parent).WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.NoAction);
            builder.Entity<Post>().Property(p => p.Title).HasMaxLength(Post.MaxTitleLength);
            builder.Entity<Post>().Property(p => p.Preview).HasMaxLength(Post.MaxPreviewLength);
            builder.Entity<Post>().Property(p => p.CoverContentType).HasMaxLength(10);
            builder.Entity<PostImage>().HasKey(i => new { i.PostId, i.Position });
            builder.Entity<PostImage>().HasOne<Post>().WithMany(p => p.Images).HasForeignKey(i => i.PostId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.Entity<PostImage>().Property(i => i.ContentType).HasMaxLength(10).IsRequired();
            builder.Entity<PostImage>().Property(i => i.Data).IsRequired();
            builder.Entity<Post>().Property(p => p.Content).IsRequired();
            builder.Entity<Post>().HasOne(p => p.User).WithMany().HasForeignKey(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.Entity<PostBook>().HasKey(p => new { p.PostId, p.BookId });
            builder.Entity<PostBook>().HasOne(p => p.Post).WithMany(p => p.Books).HasForeignKey(p => p.PostId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.Entity<PostBook>().HasOne(p => p.Book).WithMany().HasForeignKey(p => p.BookId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.Entity<FeedView>().HasKey(v => new { v.UserId, v.ItemType, v.ItemId });
            builder.Entity<FeedView>().HasIndex(v => new { v.ItemId, v.ItemType });
            builder.Entity<FeedView>().Property(v => v.ItemType).HasMaxLength(10);
            builder.Entity<FeedView>().HasOne<AppUser>().WithMany().HasForeignKey(v => v.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.Entity<FeedDelivery>().HasKey(v => new { v.UserId, v.SessionId, v.ItemType, v.ItemId });
            builder.Entity<FeedDelivery>().Property(v => v.ItemType).HasMaxLength(10);
            builder.Entity<FeedSession>().HasKey(s => new { s.UserId, s.Id });
            builder.Entity<FeedSession>().HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.Entity<FeedSession>().HasIndex(s => s.LastActivity);
            builder.Entity<FeedDelivery>().HasOne<FeedSession>().WithMany()
                .HasForeignKey(v => new { v.UserId, v.SessionId }).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<ReaderNote>().HasOne(n => n.ActiveBook).WithMany()
                .HasForeignKey(n => n.ActiveBookId).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<ReaderNote>().Property(n => n.Text).HasMaxLength(30000).IsRequired();
            builder.Entity<ReaderNote>().Property(n => n.Position).HasMaxLength(2048);
            builder.Entity<ReaderNote>().Property(n => n.Version).IsConcurrencyToken();
            builder.Entity<ReaderFile>().Property(f => f.PositionVersion).IsConcurrencyToken();
            builder.Entity<ReaderFile>().Property(f => f.Position).HasMaxLength(2048);
            builder.Entity<BookNote>().Property(n => n.QuoteLocation).HasMaxLength(2048);
            builder.Entity<PublicEdition>().Property(e => e.Content).IsRequired();
            builder.Entity<PublicEdition>().Property(e => e.Source).IsRequired();
            builder.Entity<Book>().HasOne<PublicEdition>().WithOne()
                .HasForeignKey<Book>(b => b.PublicEditionId).OnDelete(DeleteBehavior.Restrict);
            builder.Entity<ReaderFile>().HasOne<PublicEdition>().WithMany()
                .HasForeignKey(f => f.PublicEditionId).OnDelete(DeleteBehavior.Restrict);
            builder.Entity<ReaderFile>().HasKey(f => f.ActiveBookId);
            builder.Entity<ReaderFile>().HasOne(f => f.ActiveBook).WithOne()
                .HasForeignKey<ReaderFile>(f => f.ActiveBookId).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<ReaderFile>().Property(f => f.FileName).HasMaxLength(255).IsRequired();
            builder.Entity<ReaderFile>().Property(f => f.Content).IsRequired();
            builder.Ignore<ValidationResult>();
            builder.Ignore<Event>();
            builder.Entity<ReadingEvent>().HasIndex(e => new { e.UserId, e.Timestamp });
            builder.Entity<ReadingEvent>().HasIndex(e => e.ActiveBookId);
            builder.Entity<ReadingEvent>().HasOne<ActiveBook>().WithMany()
                .HasForeignKey(e => e.ActiveBookId).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<ActiveBook>().Property(b => b.ReadingFraction).IsConcurrencyToken();
            builder.Entity<OutboxMessage>().Property(m => m.MessageType).HasMaxLength(100).IsRequired();
            builder.Entity<OutboxMessage>().Property(m => m.Payload).IsRequired();
            builder.Entity<OutboxMessage>().Property(m => m.StreamKey).HasMaxLength(200).IsRequired();
            builder.Entity<OutboxMessage>().Property(m => m.LastError).HasMaxLength(1000);
            builder.Entity<OutboxMessage>().HasIndex(m => new { m.StreamKey, m.Id });

            builder.Entity<ActiveBook>().Property(b => b.ReadingNumber).HasDefaultValue(1);
            builder.Entity<ReadingEvent>().Property(e => e.ReadingNumber).HasDefaultValue(1);
            builder.Entity<BookReading>().HasKey(r => new { r.ActiveBookId, r.Number });
            builder.Entity<BookReading>().HasOne<ActiveBook>().WithMany()
                .HasForeignKey(r => r.ActiveBookId).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<ReadingGoal>().HasKey(g => g.UserId);
            builder.Entity<ReadingGoal>().HasOne<AppUser>().WithMany()
                .HasForeignKey(g => g.UserId).OnDelete(DeleteBehavior.Cascade);
            builder.Entity<ReadingGoal>().Property(g => g.TimeZone).IsRequired().HasMaxLength(100);
            builder.Entity<GoalCompletion>().HasKey(c => new { c.UserId, c.Kind, c.PeriodStart });
            builder.Entity<GoalCompletion>().HasOne<AppUser>().WithMany()
                .HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);

            builder.ApplyConfiguration(new ReadingSessionConfiguration());
            builder.Entity<PersonalBookCover>(cover =>
            {
                cover.HasKey(c => new { c.UserId, c.BookId });
                cover.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
                cover.HasOne<Book>().WithMany().HasForeignKey(c => c.BookId).OnDelete(DeleteBehavior.Cascade);
                cover.Property(c => c.Data).IsRequired();
                cover.Property(c => c.ContentType).IsRequired();
            });
            builder.Entity<LibraryPlan>(plan =>
            {
                plan.HasKey(p => new { p.UserId, p.BookId });
                plan.HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
                plan.HasOne<Book>().WithMany().HasForeignKey(p => p.BookId).OnDelete(DeleteBehavior.Cascade);
            });
            builder.ApplyConfiguration(new BookShelfConfiguration());
            builder.ApplyConfiguration(new BookShelfItemConfiguration());
            builder.ApplyConfiguration(new AppUserConfiguration());
            builder.ApplyConfiguration(new SubscriptionConfiguration());
            builder.ApplyConfiguration(new BookConfiguration());
            builder.ApplyConfiguration(new AuthorConfiguration());
            builder.ApplyConfiguration(new BookNoteConfiguration());
            builder.ApplyConfiguration(new BookOpinionConfiguration());
            builder.ApplyConfiguration(new NotificationConfiguration());
            builder.ApplyConfiguration(new BookOpinionLikeConfiguration());
            builder.ApplyConfiguration(new BookOpinionDislikeConfiguration());
            builder.ApplyConfiguration(new BookNoteLikeConfiguration());
            builder.ApplyConfiguration(new CategoryConfiguration());

            base.OnModelCreating(builder);

            builder.Ignore<Microsoft.AspNetCore.Identity.IdentityUserToken<Guid>>();

            builder.Entity<AppUser>().ToTable("Users");
            builder.Entity<AppRole>().ToTable("Roles");
            builder.Entity<Microsoft.AspNetCore.Identity.IdentityUserLogin<Guid>>().ToTable("UserLogins");
            builder.Entity<Microsoft.AspNetCore.Identity.IdentityUserRole<Guid>>().ToTable("UserRoles");
            builder.Entity<Microsoft.AspNetCore.Identity.IdentityUserClaim<Guid>>().ToTable("UserClaims");
            builder.Entity<Microsoft.AspNetCore.Identity.IdentityRoleClaim<Guid>>().ToTable("RoleClaims");
            builder.Entity("AppUserCategory").ToTable("UserFavoriteCategories");
            foreach (var entity in builder.Model.GetEntityTypes())
            {
                var name = entity.GetTableName();
                if (name != null)
                {
                    name = System.Text.RegularExpressions.Regex.Replace(name, "([A-Z]+)([A-Z][a-z])", "$1_$2");
                    name = System.Text.RegularExpressions.Regex.Replace(name, "([a-z0-9])([A-Z])", "$1_$2");
                    entity.SetTableName(name.ToLowerInvariant());
                }
            }
        }

        //TODO: Logs doesn't work
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            if (_invalidation != null)
            {
                optionsBuilder.AddInterceptors(_invalidation);
            }

            optionsBuilder.UseNpgsql(_configuration.GetPostgresSqlConnectionString());

            optionsBuilder
                .EnableSensitiveDataLogging(_configuration.GetUseSqlLogs())
                .EnableDetailedErrors();
        }

        private void UpdateCreationAndUpdateTime()
        {
            var now = DateTime.UtcNow;
            foreach (var entry in ChangeTracker.Entries<BaseEntity>().ToArray())
            {
                if (entry.Entity is Book catalogBook &&
                    (entry.State == EntityState.Added || entry.Property(nameof(Book.ImageData)).IsModified))
                {
                    catalogBook.CoverPreview = CatalogPreviews.Create(catalogBook.ImageData);
                }

                if (entry.State == EntityState.Added && entry.Entity.TimeOfCreation == default)
                    entry.Entity.TimeOfCreation = now;
                if (entry.State == EntityState.Added && entry.Entity is ActiveBook book)
                {
                    BookReadings.Add(new BookReading
                    {
                        ActiveBookId = book.Id,
                        Number = book.ReadingNumber,
                        StartedAt = book.TimeOfCreation,
                        FinishedAt = book.ReadingFraction >= 1 ? book.TimeOfCreation : null
                    });
                }

                if (entry.State == EntityState.Modified)
                {
                    if (entry.Entity is Book edited && (entry.Property(nameof(Book.Isbn)).IsModified ||
                        entry.Property(nameof(Book.ImageData)).IsModified ||
                        entry.Property(nameof(Book.OpenLibraryCoverId)).IsModified))
                    {
                        // Also clear a match committed while an editor was saving the book.
                        edited.GoogleCoverIsbn = null;
                        edited.GoogleCoverRetryAt = null;
                        entry.Property(nameof(Book.GoogleCoverIsbn)).IsModified = true;
                        entry.Property(nameof(Book.GoogleCoverRetryAt)).IsModified = true;
                    }

                    entry.Entity.TimeOfUpdate = now;
                }
            }
        }

    }
}
