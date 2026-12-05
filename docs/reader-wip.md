# Reader implementation notes

The reader stores one owner-only PDF or EPUB (maximum 50 MiB) per active book in SQL. The client creates the active book and uploads its file using `POST /api/reader` in one transaction; the legacy manual-page endpoints return HTTP 410. PDF uploads validate the actual page count on the server. Existing file replacement remains versioned and rejects a PDF shorter than previously recorded page progress. Private notes remain when a file is deleted or replaced, while deleting an active book removes its file and private notes.

Reading position is stored per file and the farthest reading fraction per active book. PDF uses page/total; EPUB uses a text-location fraction independent of layout. Reading events are stored in PostgreSQL in the same transaction as progress. Recreate the local database when switching to this version; old MongoDB events are not migrated.

For PDF files with a known page count, the server derives progress from the saved `page:N` position, validates its range and rejects a conflicting optional page number. EPUB progress remains supplied as a fraction.

Reading an EPUB updates percentage progress only, even when the active book retains a page count from an earlier file; previously recorded page counts remain unchanged.

When a PDF is attached, the saved page and its page count establish a minimum reading fraction without creating a reading event; a higher previously saved fraction is retained. A concurrent page update makes the upload fail with a conflict so it can be retried with the latest progress.

Conflicting positions require an explicit choice. A failed save can be retried, including on reconnection, and an unsaved position is recoverable in the same browser tab. File downloads and deletions check the version so a replacement cannot be mistaken for an earlier edition. Private note edits and deletions also check the version; on a conflict the client keeps the draft and lets the user refresh the note.

Complex EPUB layouts may differ from the source. Earlier SQL Server migrations were checked on an isolated LocalDB instance; migrations 005 and 006 have not been verified on SQL Server. Synthetic PDF and EPUB files were checked in an authenticated browser session against isolated databases, including file replacement, position recovery, private notes, published quotes and reading statistics. PostgreSQL migration from an existing database is covered by an integration test. Backups must include the SQL database containing book files.
