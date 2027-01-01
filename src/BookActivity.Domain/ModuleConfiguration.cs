using Ardalis.Result;
using BookActivity.Domain.Commands.AppUserCommands.EmailVerification;
using BookActivity.Domain.Achievements;
using BookActivity.Domain.Cache;
using BookActivity.Domain.Diary;
using BookActivity.Domain.Commands;
using BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook;
using BookActivity.Domain.Commands.ActiveBookCommands.RemoveActiveBook;
using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Domain.Commands.AppUserCommands.AddAppUser;
using BookActivity.Domain.Commands.AppUserCommands.Logout;
using BookActivity.Domain.Commands.AppUserCommands.PasswordRecovery;
using BookActivity.Domain.Commands.AppUserCommands.SubscribeAppUser;
using BookActivity.Domain.Commands.AppUserCommands.UnsubscribeAppUser;
using BookActivity.Domain.Commands.AppUserCommands.UpdateAppUser;
using BookActivity.Domain.Commands.AuthorCommands.AddAuthor;
using BookActivity.Domain.Commands.CategoryCommands.CreateCategory;
using BookActivity.Domain.Commands.AppUserCommands.FavoriteCategories;
using BookActivity.Domain.Commands.ReaderNotes;
using BookActivity.Domain.Commands.Shelves;
using BookActivity.Domain.Commands.Stories;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Commands.ReaderPosition;
using BookActivity.Domain.Commands.ReadingTimers;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Commands.BookCommands.AddBook;
using BookActivity.Domain.Commands.BookRequests;
using BookActivity.Domain.Commands.BookCommands.RemoveBook;
using BookActivity.Domain.Commands.BookCommands.UpdateBook;
using BookActivity.Domain.Commands.BookNoteCommands.AddBookNote;
using BookActivity.Domain.Commands.BookNoteCommands;
using BookActivity.Domain.Commands.BookOpinionCommads;
using BookActivity.Domain.Commands.BookOpinionCommads.AddBookOpinion;
using BookActivity.Domain.Commands.BookOpinionCommads.AddDislike;
using BookActivity.Domain.Commands.BookOpinionCommads.AddLike;
using BookActivity.Domain.Commands.BookOpinionCommads.RemoveDislike;
using BookActivity.Domain.Commands.BookOpinionCommads.RemoveLike;
using BookActivity.Domain.Commands.UserNotificationCommands.RemoveUserNotifications;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Events.ActiveBookStatisticEvents;
using BookActivity.Domain.Events.AppUserEvents;
using BookActivity.Domain.Events.NotificationsEvents;
using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic;
using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatisticByDay;
using BookActivity.Domain.Queries;
using BookActivity.Domain.Queries.AppUserQueries;
using BookActivity.Domain.Queries.AppUserQueries.AuthenticationUser;
using BookActivity.Domain.Queries.AppUserQueries.GetCurrentUser;
using BookActivity.Domain.Queries.UserNotifications;
using BookActivity.Domain.Models;
using BookActivity.Shared.Interfaces;
using BookActivity.Shared.Models;
using FluentValidation;
using FluentValidation.Results;
using MediatR;
using BookActivity.Domain.Dna;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;

namespace BookActivity.Domain
{
    public sealed class ModuleConfiguration : IModuleConfiguration
    {
        public IServiceCollection ConfigureDI(IServiceCollection services, IConfiguration Configuration)
        {
            ConfigureCommandHandlers(services);
            ConfigureQueryHandlers(services);
            ConfigureEventHandlers(services);
            ConfigureMemoryCache(services);

            return services;
        }

        private void ConfigureCommandHandlers(IServiceCollection services)
        {
            services.AddScoped<IRequestHandler<IssuePasswordResetLink, (Guid UserId, string Email, string Token)?>,
                ReaderPasswordRecovery>();
            services.AddScoped<IRequestHandler<ResetReaderPassword, ValidationResult>, ReaderPasswordRecovery>();
            services.AddSingleton(TimeProvider.System);
            services.AddScoped<IRequestHandler<ReadingTimer, TimerResult>, ReadingTimerHandler>();
            services.AddScoped<IRequestHandler<RecordReaderActivity, TimerResult>, ReadingTimerHandler>();
            services.AddScoped<EmailCodes>();
            services.AddScoped<IRequestHandler<TelegramBrowserLogin, TelegramBrowserResult>, TelegramBrowserHandler>();
            services.AddScoped<IRequestHandler<ConfirmTelegramBrowser, TelegramBrowserResult>, TelegramBrowserHandler>();
            services.AddScoped<IRequestHandler<TelegramLogin, TelegramLoginResult>, TelegramAccountHandler>();
            services.AddScoped<IRequestHandler<GetTelegramSettings, TelegramSettings>, TelegramAccountHandler>();
            services.AddScoped<IRequestHandler<SaveTelegramSettings, ApiErrorCode?>, TelegramAccountHandler>();
            services.AddScoped<IRequestHandler<UnlinkLogin, ApiErrorCode?>, UnlinkLoginHandler>();
            services.AddScoped<IRequestHandler<RequestEmailCode, ValidationResult>, EmailCommandHandler>();
            services.AddScoped<IRequestHandler<ConfirmEmailChange, ValidationResult>, EmailCommandHandler>();
            RegisterValidation<RequestEmailCode, RequestEmailCodeValidator>(services);
            RegisterValidation<ConfirmEmailChange, ConfirmEmailChangeValidator>(services);
            RegisterValidation<ResetReaderPassword, ResetReaderPasswordValidator>(services);
            services.AddScoped<IRequestHandler<GetStories, StorySummary[]>, StoryHandler>();
            services.AddScoped<IRequestHandler<GetAdminStories, AdminStorySummary[]>, StoryHandler>();
            services.AddScoped<IRequestHandler<GetStory, StoryDetails>, StoryHandler>();
            services.AddScoped<IRequestHandler<SaveStory, ValidationResult>, StoryHandler>();
            services.AddScoped<IRequestHandler<RecordStoryEvent, ValidationResult>, StoryHandler>();
            RegisterValidation<SaveStory, SaveStoryValidator>(services);
            RegisterValidation<RecordStoryEvent, RecordStoryEventValidator>(services);
            services.AddScoped<IRequestHandler<SubmitBookRequest, bool>, BookRequestHandler>();
            services.AddScoped<IRequestHandler<PendingBookRequests, BookRequest[]>, BookRequestHandler>();
            services.AddScoped<IRequestHandler<ResolveBookRequest, ApiErrorCode?>, BookRequestHandler>();
            services.AddScoped<IRequestHandler<GetReaderDna, ReaderDna>, DnaQueryHandler>();
            services.AddScoped<IRequestHandler<GetBookDna, BookDna>, DnaQueryHandler>();
            services.AddScoped<IRequestHandler<SaveDnaFeedback, ValidationResult>, DnaFeedbackHandler>();
            RegisterValidation<SaveDnaFeedback, DnaFeedbackValidator>(services);
            services.AddScoped<IRequestHandler<GetDiary, DiarySummary>, DiaryQuery>();
            services.AddScoped<IRequestHandler<GetReadingMonth, ReadingMonth>, ReadingMonthQuery>();
            services.AddSingleton<ReadingStoryCards>();
            services.AddSingleton<IRequestHandler<PrepareReadingStory, (Guid, PostError)>>(
                s => s.GetRequiredService<ReadingStoryCards>());
            services.AddSingleton<IRequestHandler<GetReadingStory, byte[]>>(
                s => s.GetRequiredService<ReadingStoryCards>());
            services.AddScoped<IRequestHandler<SaveGoals, bool>, DiaryCommands>();
            services.AddScoped<IRequestHandler<SaveReadingTimeZone, bool>, DiaryCommands>();
            services.AddScoped<IRequestHandler<Reread, bool>, DiaryCommands>();
            services.AddScoped<IRequestHandler<SetDeadline, bool>, DiaryCommands>();
            services.AddScoped<IRequestHandler<GetAchievements, ProfileAchievements>, AchievementsHandler>();
            services.AddScoped<IRequestHandler<SetFeaturedAchievements, ProfileAchievements>, AchievementsHandler>();
            services.AddScoped<IRequestHandler<SetWantedBook, bool>, SetWantedBookHandler>();
            services.AddScoped<IRequestHandler<GetShelfLayout, ShelfLayout>, ShelfHandler>();
            services.AddScoped<IRequestHandler<RenameShelf, ShelfStatus>, ShelfHandler>();
            services.AddScoped<IRequestHandler<SaveShelfOrder, ShelfStatus>, ShelfHandler>();
            services.AddScoped<IRequestHandler<ListShelves, ShelfSummary[]>, ShelfHandler>();
            services.AddScoped<IRequestHandler<ListShelfBooks, FeedBook[]>, ShelfHandler>();
            services.AddScoped<IRequestHandler<CreateShelf, ShelfStatus>, ShelfHandler>();
            services.AddScoped<IRequestHandler<SetShelfBook, ShelfStatus>, ShelfHandler>();
            services.AddScoped<IRequestHandler<DeleteShelf, ShelfStatus>, ShelfHandler>();
            services.AddScoped<IRequestHandler<SetFavoriteCategories, bool>, SetFavoriteCategoriesHandler>();
            services.AddScoped<IRequestHandler<CreateCategoryCommand, CategoryResult>, CreateCategoryCommandHandler>();
            services.AddScoped<IRequestHandler<ListReaderNotes, ReaderNoteResult>, ReaderNoteHandler>();
            services.AddScoped<IRequestHandler<GetFeed, IReadOnlyList<FeedItem>>, FeedHandler>();
            services.AddScoped<IRequestHandler<GetReadingMemory, ReadingMemory>, GetReadingMemoryHandler>();
            services.AddScoped<IRequestHandler<GetGuestFeed, IReadOnlyList<FeedItem>>, GuestFeedHandler>();
            services.AddScoped<IRequestHandler<GetPosts, IReadOnlyList<FeedItem>>, GetPostsHandler>();
            services.AddScoped<IRequestHandler<GetPost, FeedItem>, GetPostHandler>();
            services.AddScoped<IRequestHandler<GetPostComments, PostCommentPage>, PostCommentsHandler>();
            services.AddScoped<IRequestHandler<AddPostComment, bool>, PostCommentsHandler>();
            services.AddScoped<IRequestHandler<ChangePostCommentLike, bool>, PostCommentsHandler>();
            services.AddScoped<IRequestHandler<ChangePostLike, bool>, PostCommentsHandler>();
            services.AddScoped<IRequestHandler<GetPostLike, PostLikeResult>, PostCommentsHandler>();
            services.AddScoped<IRequestHandler<GetOtherLike, PostLikeResult>, PostCommentsHandler>();
            services.AddScoped<IRequestHandler<ChangePersonalCover, PostError?>, PersonalCoverHandler>();
            services.AddScoped<IRequestHandler<GetPersonalCover, PersonalBookCover>, PersonalCoverHandler>();
            services.AddScoped<IRequestHandler<GetBookCover, BookCover>, GetBookCoverHandler>();
            services.AddScoped<IRequestHandler<GetPostImage, PostImage>, GetPostImageHandler>();
            services.AddScoped<IRequestHandler<GetFeedAvatar, FeedAvatar>, GetFeedAvatarHandler>();
            services.AddScoped<IRequestHandler<CreatePost, PostError>, CreatePostHandler>();
            services.AddScoped<IRequestHandler<EditPost, PostError?>, EditPostHandler>();
            services.AddScoped<IRequestHandler<ValidatePostImage, PostError>, ValidatePostImageHandler>();
            services.AddScoped<IRequestHandler<DeletePost, bool>, DeletePostHandler>();
            services.AddScoped<IRequestHandler<MarkFeedViews, bool>, MarkFeedViewsHandler>();
            services.AddScoped<IRequestHandler<CreateReaderNote, ReaderNoteResult>, ReaderNoteHandler>();
            services.AddScoped<IRequestHandler<UpdateReaderNote, ReaderNoteResult>, ReaderNoteHandler>();
            services.AddScoped<IRequestHandler<DeleteReaderNote, ReaderNoteResult>, ReaderNoteHandler>();
            services.AddScoped<IRequestHandler<GetReaderPosition, ReaderPositionResult>, ReaderPositionHandler>();
            services.AddScoped<IRequestHandler<UpdatePaperPage, ReaderFileResult>, ReadingProgressHandler>();
            services.AddScoped<IRequestHandler<CompleteReading, ReaderFileResult>, ReadingProgressHandler>();
            services.AddScoped<IRequestHandler<UpdateReaderPosition, ReaderPositionResult>, ReaderPositionHandler>();
            services.AddScoped<IRequestHandler<AddActiveBookCommand, ValidationResult>, AddActiveBookCommandHandler>();
            services.AddScoped<IRequestHandler<RemoveActiveBookCommand, ValidationResult>,
                RemoveActiveBookCommandHandler>();

            services.AddScoped<IRequestHandler<AddBookCommand, ValidationResult>, AddBookCommandHandler>();
            services.AddScoped<IRequestHandler<UpdateBookCommand, ValidationResult>, UpdateBookCommandHandler>();
            services.AddScoped<IRequestHandler<RemoveBookCommand, ValidationResult>, RemoveBookCommandHandler>();

            services.AddScoped<IRequestHandler<AddAppUserCommand, ValidationResult>, AddAppUserCommandHandler>();
            services.AddScoped<IRequestHandler<ExternalLogin, ApiErrorCode?>, ExternalLoginHandler>();
            services.AddScoped<IRequestHandler<LogoutCommand, LogoutStatus>, LogoutCommandHandler>();
            services.AddScoped<IRequestHandler<SubscribeAppUserCommand, ValidationResult>,
                SubscribeAppUserCommandHandler>();
            services.AddScoped<IRequestHandler<UpdateAppUserCommand, ValidationResult>, UpdateAppUserCommandHandler>();
            services.AddScoped<IRequestHandler<UnsubscribeAppUserCommand, ValidationResult>,
                UnsubscribeAppUserCommandHandler>();

            services.AddScoped<IRequestHandler<AddBookNoteCommand, ValidationResult>, AddBookNoteCommandHandler>();
            services.AddScoped<IRequestHandler<ChangeQuoteLike, ValidationResult>, ChangeQuoteLikeHandler>();
            services.AddScoped<IRequestHandler<DeleteQuote, ValidationResult>, DeleteQuoteHandler>();

            services.AddScoped<IRequestHandler<AddAuthorCommand, ValidationResult>, AddAuthorCommandHandler>();

            services.AddScoped<IRequestHandler<AddBookOpinionCommand, ValidationResult>,
                AddBookOpinionCommandHandler>();
            services.AddScoped<IRequestHandler<EditBookOpinion, ValidationResult>, BookOpinionAuthorHandler>();
            services.AddScoped<IRequestHandler<DeleteBookOpinion, ValidationResult>, BookOpinionAuthorHandler>();
            services.AddScoped<IRequestHandler<AddDislikeCommand, ValidationResult>, AddDislikeCommandHandler>();
            services.AddScoped<IRequestHandler<AddLikeCommand, ValidationResult>, AddLikeCommandHandler>();
            services.AddScoped<IRequestHandler<RemoveDislikeCommand, ValidationResult>, RemoveDislikeCommandHandler>();
            services.AddScoped<IRequestHandler<RemoveLikeCommand, ValidationResult>, RemoveLikeCommandHandler>();

            services.AddScoped<IRequestHandler<RemoveUserNotificationsCommand, ValidationResult>,
                RemoveUserNotificationsCommandHandler>();

            RegisterValidation<AddAppUserCommand, ProfileValidation>(services);
            RegisterValidation<UpdateAppUserCommand, ProfileValidation>(services);
            RegisterValidation<AddAuthorCommand, AddAuthorCommandValidation>(services);
            RegisterValidation<AddActiveBookCommand, AddActiveBookCommandValidation>(services);
            RegisterValidation<RemoveActiveBookCommand, RemoveActiveBookCommandValidation>(services);
            RegisterValidation<AddBookCommand, AddBookCommandValidation>(services);
            RegisterValidation<UpdateBookCommand, UpdateBookCommandValidation>(services);
            RegisterValidation<RemoveBookCommand, RemoveBookCommandValidation>(services);
            RegisterValidation<EditBookOpinion, EditBookOpinionValidation>(services);
            RegisterValidation<AddBookOpinionCommand, AddBookOpinionCommandValidation>(services);
            RegisterValidation<SubscribeAppUserCommand, SubscribeAppUserCommandValidation>(services,
                updateCommandResult: false);
            RegisterValidation<UnsubscribeAppUserCommand, UnsubscribeAppUserCommandValidation>(services,
                updateCommandResult: false);
            RegisterValidation<ChangeQuoteLike, ChangeQuoteLikeValidation>(services, updateCommandResult: false);
        }

        private static void RegisterValidation<TCommand, TValidator>(IServiceCollection services,
            bool updateCommandResult = true)
            where TCommand : Command
            where TValidator : class, IValidator<TCommand>
        {
            services.AddScoped<IValidator<TCommand>, TValidator>();
            services.AddScoped<IPipelineBehavior<TCommand, ValidationResult>>(provider =>
                new CommandValidationBehavior<TCommand>(provider.GetRequiredService<IValidator<TCommand>>(),
                    updateCommandResult));
        }

        private void ConfigureQueryHandlers(IServiceCollection services)
        {
            services.AddScoped<IRequestHandler<GetUserNotificationsQuery, UserNotification[]>,
                GetUserNotificationsQueryHandler>();
            services.AddScoped<IRequestHandler<GetNotificationInbox, NotificationInbox>,
                GetNotificationInboxHandler>();
            services.AddScoped<IRequestHandler<GetNotificationAvatar, NotificationAvatar>,
                GetNotificationAvatarHandler>();
            services.AddScoped<IRequestHandler<GetActiveBookStatisticQuery, ActiveBooksStatistic>,
                GetActiveBookStatisticQueryHandler>();
            services.AddScoped<
                IRequestHandler<GetActiveBooksStatisticByDayQuery, IEnumerable<ActiveBookStatisticByDay>>,
                GetActiveBooksStatisticByDayQueryHandler>();

            services.AddScoped<IRequestHandler<AuthenticationUserQuery, Result<AuthenticationResult>>,
                AuthenticationUserQueryHandler>();
            services.AddScoped<IRequestHandler<GetCurrentUserQuery, CurrentUser>, GetCurrentUserQueryHandler>();
            services.AddScoped<IRequestHandler<GetLinkableProvidersQuery, string[]>, GetLinkableProvidersQueryHandler>();
        }

        private void ConfigureEventHandlers(IServiceCollection services)
        {
            services.AddScoped<INotificationHandler<AddActiveBookEvent>, NotificationsEventHandler>();
            services.AddScoped<INotificationHandler<SubscribeAppUserEvent>, NotificationsEventHandler>();

            services.AddScoped<INotificationHandler<AddActiveBookEvent>, ActiveBookStatisticEventHandler>();
            services.AddScoped<INotificationHandler<UpdateActiveBookEvent>, ActiveBookStatisticEventHandler>();
            services.AddScoped<INotificationHandler<RemoveActiveBookEvent>, ActiveBookStatisticEventHandler>();
        }

        private void ConfigureMemoryCache(IServiceCollection services)
        {
            services.AddMemoryCache();
            services.AddSingleton<ActiveBookStatisticCache>();
            services.AddSingleton<CatalogCache>();

        }
    }
}
