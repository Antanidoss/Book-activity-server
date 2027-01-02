using BookActivity.Domain.Cache;
using BookActivity.Domain.Models;
using BookActivity.Domain.Dna;
using BookActivity.Domain.Achievements;
using System.Collections.Generic;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Interfaces
{
    public interface IDbContext
    {
        DbSet<Story> Stories
        {
            get;
        }

        DbSet<StoryRead> StoryReads
        {
            get;
        }

        Task<int> RecordStoryReadAsync(Guid storyId, Guid userId, StoryProgress progress, DateTime now,
            CancellationToken ct);

        DbSet<BookAnalysis> BookAnalyses
        {
            get;
        }
        DbSet<BookTag> BookTags
        {
            get;
        }
        DbSet<BookImpression> BookImpressions
        {
            get;
        }
        DbSet<DnaUsage> DnaUsage
        {
            get;
        }

        DbSet<AchievementProfile> AchievementProfiles
        {
            get;
        }

        DbSet<TelegramPreferences> TelegramPreferences
        {
            get;
        }

        DbSet<IdentityUserLogin<Guid>> UserLogins
        {
            get;
        }

        DbSet<PostComment> PostComments

        {

            get; set;

        }
        DbSet<PostCommentLike> PostCommentLikes
        {
            get; set;
        }
        DbSet<PostLike> PostLikes
        {
            get; set;
        }
        DbSet<PostImage> PostImages
        {
            get; set;
        }

        DbSet<PostBook> PostBooks
        {
            get; set;
        }
        DbSet<Post> Posts
        {
            get; set;
        }
        DbSet<FeedView> FeedViews
        {
            get; set;
        }
        DbSet<FeedDelivery> FeedDeliveries
        {
            get; set;
        }
        DbSet<FeedSession> FeedSessions
        {
            get; set;
        }
        DbSet<BookReading> BookReadings
        {
            get; set;
        }

        DbSet<GoalCompletion> GoalCompletions
        {
            get;
        }

        DbSet<ReadingGoal> ReadingGoals
        {
            get; set;
        }

        DbSet<ReadingSession> ReadingSessions
        {
            get; set;
        }

        DbSet<PersonalBookCover> PersonalBookCovers
        {
            get; set;
        }

        DbSet<LibraryPlan> LibraryPlans
        {
            get; set;
        }

        DbSet<BookShelf> BookShelves
        {
            get; set;
        }

        DbSet<BookShelfItem> BookShelfItems
        {
            get; set;
        }

        DbSet<ReadingEvent> ReadingEvents
        {
            get; set;
        }

        DbSet<OutboxMessage> OutboxMessages
        {
            get; set;
        }
        DbSet<EmailChallenge> EmailChallenges
        {
            get;
        }

        DbSet<BookRequest> BookRequests
        {
            get;
        }

        DbSet<Book> Books
        {
            get; set;
        }
        DbSet<AppUser> Users
        {
            get; set;
        }
        DbSet<ActiveBook> ActiveBooks
        {
            get; set;
        }
        DbSet<Category> Categories
        {
            get; set;
        }
        DbSet<Author> Authors
        {
            get; set;
        }
        DbSet<BookOpinion> BookOpinions
        {
            get; set;
        }
        DbSet<BookNote> BookNotes
        {
            get; set;
        }
        DbSet<ReaderNote> ReaderNotes
        {
            get; set;
        }
        DbSet<PublicEdition> PublicEditions
        {
            get; set;
        }

        DbSet<ReaderFile> ReaderFiles
        {
            get; set;
        }
        DbSet<Notification> Notifications
        {
            get; set;
        }
        DbSet<Subscription> Subscriptions
        {
            get; set;
        }
        DbSet<BookNoteLike> BookNoteLikes
        {
            get; set;
        }
        DbSet<BookOpinionLike> BookOpinionLikes
        {
            get; set;
        }
        DbSet<BookOpinionDislike> BookOpinionDislikes
        {
            get; set;
        }
        DatabaseFacade Database
        {
            get;
        }
        Task<List<AchievementContribution>> ReadAchievementContributionsAsync(Guid userId, string activity,
            int maxThreshold, CancellationToken ct);

        void InvalidateAfterCommit(CatalogPart part, Guid userId);

        Task AcquireLockAsync(string resource, CancellationToken cancellationToken = default);
        Task<int> DeleteLoginAsync(Guid userId, string provider, string key, CancellationToken ct);
        Task<IDbContextTransaction> BeginReadSnapshotAsync(CancellationToken cancellationToken);
        Task SaveCommandChangesAsync(CancellationToken cancellationToken = default);
        Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
        void ClearChangeTracker();
        bool IsBookTitleConflict(DbUpdateException exception);
        bool IsMissingBookSelection(DbUpdateException exception);
        EntityEntry<TEntity> Entry<TEntity>(TEntity entity) where TEntity : class;
    }
}
