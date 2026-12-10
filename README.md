# **Books activity**

#### This project has been designed to teach and apply skills.
#### The project provides a kind of social network for book lovers.
# The main functionality of the project:
- The sequel contains a large number of books. You can make them active and then indicate how much you read and what progress you have.
- You can leave reviews about the book.
- You can subscribe to a friend of a user and see what he reads, what reviews he leaves about the book.
- Can take notes on and quotes.
- You can give your assessment of the review or quote from.

# Technologies implemented:
- .NET 10
- ASP.NET Core 10
- Entity Framework Core 10
- Identity
- AutoMapper
- MediatR
- .NET DevPack
- .NET DevPack.Identity
- FluentValidator
- Swagger
- SignalR

# Architecture:
- Full architecture with responsibility separation concerns, SOLID and Clean Code
- Domain Driven Design (Layers and Domain Model Pattern)
- Domain Events
- Domain Notification
- Domain Validations
- CQRS (Imediate Consistency)
- Event Sourcing
- Unit of Work
- Repository

HTTP controllers translate requests and responses and dispatch commands or queries through MediatR. Business rules and use cases belong in handlers; GraphQL keeps deferred queries and batch loading while delegating business filters and summaries to handlers.

Format C# with `dotnet format whitespace BookActivity.sln` and `dotnet format style BookActivity.sln --diagnostics IDE2000 IDE2001 IDE2003 --severity info`. CI checks both commands with `--verify-no-changes`. These newline rules in `.editorconfig` are experimental .NET analyzer rules.

# How to start a project locally

#### 1. Clone the repository
---
#### 2. Unit git submodule
### `git submodule intit`
---
#### 3. At the root directory, restore required packages by running:
### `dotnet restore`
---
#### 4. Configure the PostgreSQL connection string in appsettings.Development.json or `ConnectionStrings__PostgresSQL`

PostgreSQL is the only supported relational database. Existing SQL Server databases must be migrated separately before switching.

Authentication uses an HTTPS-only HttpOnly Identity cookie. Set `ClientAddress` to the exact frontend origin; write requests require a matching browser `Origin`. JWT keys are no longer used. Session lifetime, CSRF protection, deployment and demo-account settings are described in [authentication.md](docs/authentication.md).
---
#### 5. Next, build the solution by running:
### `dotnet build`
---
#### 6. Once the front end has started, within the \src\BookActivity.Api directory, launch the back end by running:
### `dotnet run`
---
#### 7. Copy the address and go to the site


# Running tests

## Журналы

API пишет события в stdout и в `logs/log-<дата>.txt`. На Render используйте журналы сервиса: файлы внутри контейнера не являются постоянным хранилищем. Для HTTP-запроса записываются метод, путь, статус, длительность и идентификатор запроса; тот же идентификатор добавляется к неожиданным ошибкам GraphQL, которые могут возвращаться с HTTP 200. Строка запроса, заголовки, cookie и тела запросов в эту запись не включаются. Успешная и неудачная инициализация БД различима по сообщениям о начале и завершении; сбои запуска записывает хост. Ошибки доставки outbox содержат ID, тип и номер попытки сообщения.

В журналах исключений могут оказаться диагностические данные библиотек и пути к файлам: ограничьте доступ и срок хранения. Не размещайте секреты в пути URL. `UseSqlLogs=true` включает вывод чувствительных значений EF Core; оставляйте его выключенным в production. При необходимости долгого хранения настройте экспорт журналов в доступное вам хранилище.

## Catalog data

The initial catalog is stored as JSON and cover files in `src/BookActivity.Initialization/SeedData/` and is included in build/publish output. New databases load it automatically. To add records to an existing database, run `dotnet run --project src/BookActivity.Api --no-launch-profile -- --import-catalog ./src/BookActivity.Initialization/SeedData` with the usual database configuration. Existing records are preserved. See [catalog import instructions](docs/catalog-import.md) for the format, image storage and reconciliation of older databases.

For machine-translated Russian book descriptions in Development, start the local translator with `docker compose up -d translator`. Its first startup downloads the configured language models into a persistent Docker volume. Override the translation endpoint with `OpenLibrary__TranslationUrl`.

The background Open Library import is enabled in Production and Development. Configure its interval and batch size through `OpenLibrary__IntervalDays` and `OpenLibrary__BooksPerRun`; set `OpenLibrary__Enabled` to override the default. Details and data-use limitations are in the [catalog import instructions](docs/catalog-import.md).

## Test execution

Post image validation and lossless compression use `pngcheck`, libjpeg-turbo (`djpeg` and `jpegtran`), and `oxipng` 10.2.1. The Docker image includes them. For local runs and tests, install these tools on PATH. On Windows with conda-forge, run `conda install -c conda-forge pngcheck libjpeg-turbo oxipng=10.2.1` in the active environment.

Run `dotnet test BookActivity.sln` with PostgreSQL running. The defaults are in `src/BookActivity.Common.Test/appsettings.json`; override them with the `ConnectionStrings__PostgresSQL` environment variable when needed. The PostgreSQL user needs permission to create and drop databases.

Each integration test creates a uniquely named `BookActivityTest_<id>` PostgreSQL database and deletes it afterward. A forcibly interrupted run may leave databases behind; check their names and contents before deleting them.

# How to start a project with docker

#### 1. Clone the repository
---
#### 2. Run docker-compose file
### `docker-compose up`
---
#### 3. If everything went well, then go to the website at http://localhost:5001/books


## Надёжность и обновление схемы

Изменения прогресса и уведомления используют транзакционную очередь SQL. Для PostgreSQL схема обновляется миграциями; порядок обновления, резервного копирования и настройки постоянных ключей сессий описан в [инструкции развёртывания](docs/deployment.md). Подробнее об [ограничениях доставки](docs/reliability.md).

## Отзывы, очередь и Docker

Проверки отзывов, повторные реакции/подписки и актуальный Docker/CI описаны в [audit-fixes.md](docs/audit-fixes.md). Для существующего Docker-развёртывания сначала выполните описанное резервное копирование: исправление путей томов не переносит старые данные.

GitHub Actions runs the solution tests with PostgreSQL on every push and on pull requests targeting `dev` or `prod`. Successful pushes to `prod` publish Docker images.

Reading history is stored in PostgreSQL. Existing MongoDB history is not migrated; recreate the local PostgreSQL database when switching to this version.

### Quotes

Published quotes are stored separately from ordinary notes using `BookNotes.IsQuote`. The book page orders quotes by likes and displays ten per page; profiles show the user's published quotes. Authenticated users can add or remove one like per quote. Ordinary notes are not included in public quote lists.

PostgreSQL table names use `snake_case`. Post-to-book links are stored in `post_books`; existing post links are not migrated from `Posts.BookId`. Quote dislikes are not supported and their table is no longer created.
