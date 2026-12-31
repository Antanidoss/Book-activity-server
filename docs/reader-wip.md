# Reader implementation notes

The reader stores one owner-only PDF, EPUB or FB2 (maximum 50 MiB) per active book in SQL. The client creates the active book and uploads its file using `POST /api/reader` in one transaction; the legacy manual-page endpoints return HTTP 410. PDF uploads validate the actual page count on the server. Existing file replacement remains versioned and rejects a PDF shorter than previously recorded page progress. Private notes remain when a file is deleted or replaced, while deleting an active book removes its file and private notes.

Both upload endpoints accept uncompressed `.fb2` files. The server checks FictionBook XML for a body with readable section text, prohibits DTDs and stores the original bytes. The browser prepares the book for the EPUB reader when opening it. FB2 uses the same text positions and progress fractions as EPUB.

Reading position is stored per file and the farthest reading fraction per active book. PDF uses page/total; EPUB uses a text-location fraction independent of layout. Reading events are stored in PostgreSQL in the same transaction as progress. Recreate the local database when switching to this version; old MongoDB events are not migrated.

Replacing a PDF with another PDF preserves the last open page, even after paging backwards. The replacement must contain the farthest page reached. For older PDF files, the migration estimates that page from the stored fraction and page count and also considers the last saved position.

For PDF files with a known page count, the server derives progress from the saved `page:N` position, validates its range and rejects a conflicting optional page number. EPUB progress remains supplied as a fraction.

Reading an EPUB updates percentage progress only. A PDF's validated page count belongs to its file version. Paper books store the edition’s total page count on the active book. POST /api/reader/paper creates one with an optional starting page (zero by default). PUT /api/reader/paper/{activeBookId}/page accepts the owner's new whole page number up to that total. The starting page establishes a baseline. Later advances create progress events, and reaching the final page finishes the book.

Attaching a PDF preserves the existing reading fraction without creating a reading event. A concurrent progress update makes the upload fail with a conflict so it can be retried with the latest progress.

Conflicting positions require an explicit choice. A failed save can be retried, including on reconnection, and an unsaved position is recoverable in the same browser tab. File downloads and deletions check the version so a replacement cannot be mistaken for an earlier edition. Private note edits and deletions also check the version; on a conflict the client keeps the draft and lets the user refresh the note.

Complex EPUB layouts may differ from the source. Synthetic PDF and EPUB files were checked in an authenticated browser session against isolated databases, including file replacement, position recovery, private notes, published quotes and reading statistics. Backups must include the SQL database containing book files.
