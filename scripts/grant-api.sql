-- Run as the schema owner after --migrate. New tables require an explicit grant.
GRANT USAGE ON SCHEMA public TO book_activity_api;
GRANT SELECT ON public."__EFMigrationsHistory", public.achievement_activity, public.public_editions,
    public.role_claims, public.user_claims TO book_activity_api;
GRANT SELECT, INSERT ON public.data_protection_keys, public.goal_completions, public.roles, public.user_roles,
    public.user_logins, public.book_tags TO book_activity_api;
GRANT SELECT, INSERT, UPDATE ON public.users, public.book_analyses,
    public.book_impressions, public.dna_usage, public.stories, public.story_reads TO book_activity_api;
GRANT SELECT, INSERT, DELETE ON public.personal_book_covers TO book_activity_api;
GRANT SELECT, DELETE ON public.telegram_logins, public.oauth_logins TO book_activity_api;
GRANT SELECT, INSERT, UPDATE, DELETE ON
    public.achievement_profiles, public.active_books, public.authors, public.book_author,
    public.book_category, public.book_note_likes, public.book_notes, public.book_opinion_dislikes,
    public.book_opinion_likes, public.book_opinions, public.book_readings, public.book_requests,
    public.book_shelf_items, public.book_shelves, public.books, public.categories, public.email_challenges,
    public.feed_deliveries, public.feed_sessions, public.feed_views, public.library_plans, public.notifications,
    public.open_library_import_states, public.open_library_manual_run, public.open_library_records,
    public.open_library_skipped_works, public.outbox_messages, public.post_books, public.post_comment_likes,
    public.post_comments, public.post_images, public.post_likes, public.posts, public.reader_files,
    public.reader_notes, public.reading_events, public.reading_goals, public.reading_sessions, public.subscriptions,
    public.telegram_preferences, public.user_favorite_categories, public.wanted_books TO book_activity_api;
GRANT USAGE ON SEQUENCE public."data_protection_keys_Id_seq", public."open_library_import_states_Id_seq",
    public."outbox_messages_Id_seq" TO book_activity_api;

DO $$
BEGIN
    IF to_regnamespace('hangfire') IS NOT NULL THEN
        GRANT USAGE ON SCHEMA hangfire TO book_activity_api;
        GRANT SELECT, INSERT, UPDATE, DELETE ON hangfire.aggregatedcounter, hangfire.counter, hangfire.hash,
            hangfire.job, hangfire.jobparameter, hangfire.jobqueue, hangfire.list, hangfire.lock,
            hangfire.server, hangfire.set, hangfire.state TO book_activity_api;
        GRANT USAGE ON ALL SEQUENCES IN SCHEMA hangfire TO book_activity_api;
    END IF;
END $$;
