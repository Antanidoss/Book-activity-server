# **Books activity**

[Кэш каталога и HTTP-обложки](docs/catalog-cache.md)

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

Для регистрации по email, первого входа через Яндекс ID, смены почты и восстановления пароля настройте [отправку писем через Resend](docs/authentication.md#настройка-отправки). Перед обновлением изучите [условия перехода](docs/authentication.md#подтверждение-и-смена-почты).

#### 1. Clone the repository
---
#### 2. Unit git submodule
### `git submodule intit`
---
#### 3. At the root directory, restore required packages by running:
### `dotnet restore`
---
#### 4. Configure the PostgreSQL connection string in appsettings.Development.json or `ConnectionStrings__PostgresSQL`

Use PostgreSQL 17 or later with UTF-8 encoding and the `pg_trgm` extension available. EF migrations enable the extension. See [deployment requirements](docs/deployment.md) for permissions and upgrade planning. Existing SQL Server databases must be migrated separately before switching.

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

For a one-time bulk import, apply the `TrackOpenLibraryArrivals` migration and follow the [Open Library dump instructions](docs/catalog-import.md#однократный-импорт-архива-open-library). A successful import switches discovery to Russian editions created since the snapshot date. Existing books are preserved on reruns.

By default, Open Library imports run daily at 05:00 UTC (08:00 Minsk time) and add up to 1,000 new books per cycle. Development also starts an import when the API starts. Set `OpenLibrary__IntervalDays` to skip days between imports, `OpenLibrary__BooksPerRun` to change the batch size, or `OpenLibrary__Enabled=false` to disable the job. Administrators can open `/hangfire/recurring` on the API host and trigger `open-library-import` without moving the scheduled import. Details and data-use limitations are in the [catalog import instructions](docs/catalog-import.md).

## Test execution

Post image validation and lossless compression use `pngcheck`, libjpeg-turbo (`djpeg` and `jpegtran`), and `oxipng` 10.2.1. The Docker image includes them. For local runs and tests, install these tools on PATH. On Windows with conda-forge, run `conda install -c conda-forge pngcheck libjpeg-turbo oxipng=10.2.1` in the active environment.

Run `dotnet test BookActivity.sln` with an isolated PostgreSQL instance. The defaults are in `src/BookActivity.Common.Test/appsettings.json`. Override them with `ConnectionStrings__PostgresSQL` when needed. The test user needs `CREATEDB` and `CREATEROLE` to create and remove temporary databases and the test API login.

NUnit runs up to four fixtures concurrently. Each integration test gets a separate `BookActivityTest_<id>` database cloned from a template migrated once per run. Tests delete their copies and the suite drops `BookActivityTemplate_<id>` at teardown. Migration and reliability tests (`FreshDatabase`) apply migrations from scratch on the regular PostgreSQL instance. CI uses `ConnectionStrings__FastPostgres` for disposable clones on a second PostgreSQL instance backed by tmpfs with durability disabled. Leave this override unset to run everything on the regular instance. A forcibly interrupted run may leave databases behind; check their names and contents before deleting them.

# How to start a project with docker

#### 1. Clone the repository
---
#### 2. Run docker-compose file
### `docker-compose up`
---
#### 3. If everything went well, then go to the website at http://localhost:5001/books


## Надёжность и обновление схемы

Изменения прогресса и уведомления используют транзакционную очередь SQL. В Production перед запуском API обновите схему PostgreSQL отдельной командой `dotnet BookActivity.Api.dll --migrate` и выдайте права роли API. Порядок обновления, резервного копирования и хранения ключей сессий в PostgreSQL описан в [инструкции развёртывания](docs/deployment.md). Подробнее об [ограничениях доставки](docs/reliability.md).

## Отзывы, очередь и Docker

Проверки отзывов, повторные реакции/подписки и актуальный Docker/CI описаны в [audit-fixes.md](docs/audit-fixes.md). Для существующего Docker-развёртывания сначала выполните описанное резервное копирование: исправление путей томов не переносит старые данные.

GitHub Actions runs the solution tests with PostgreSQL on every push and on pull requests targeting `dev` or `prod`. Successful pushes to `prod` publish Docker images.

Reading history is stored in PostgreSQL. Existing MongoDB history is not migrated; recreate the local PostgreSQL database when switching to this version.

### Quotes

Published quotes are stored separately from ordinary notes using `BookNotes.IsQuote`. The book page orders quotes by likes and displays ten per page; profiles show the user's published quotes. Authenticated users can add or remove one like per quote. Ordinary notes are not included in public quote lists.

PostgreSQL table names use `snake_case`. Post-to-book links are stored in `post_books`; existing post links are not migrated from `Posts.BookId`. Quote dislikes are not supported and their table is no longer created.

## Monitoring with Grafana

Для проверки рекламного маршрута запустите [локальный нагрузочный тест](docs/ad-route-load.md).

The optional local monitoring stack displays API availability, request rate, server errors, response-time p95, process memory and CPU. It uses Prometheus with 15-day retention and a provisioned Grafana dashboard. It does not collect logs, database metrics, or outbox metrics.

From the server repository, prepare the HTTPS certificate as described in [the Compose instructions](docs/audit-fixes.md), then set a local Grafana password and the two required Production account credentials. On an existing database, use the same email addresses already configured for those accounts. Start both profiles:

```powershell
$env:GRAFANA_ADMIN_PASSWORD = '<choose a local password>'
$env:PRODUCTION_ADMIN_EMAIL = '<admin email>'
$env:PRODUCTION_ADMIN_PASSWORD = '<admin password>'
$env:PRODUCTION_EDITORIAL_EMAIL = '<editorial email>'
$env:PRODUCTION_EDITORIAL_PASSWORD = '<editorial password>'
docker compose -f docker-compose.yml -f monitoring/docker-compose.yml --profile api --profile monitoring up -d --build
```

Open http://localhost:3001 and sign in as `admin` with the chosen password. Find **Book Activity API** under Dashboards. Requests and latency graphs need traffic and a few minutes of samples. Grafana and Prometheus data persist in Docker volumes. Changing the environment password after Grafana has initialized its volume does not reset the existing administrator password.

The monitoring override enables an unauthenticated metrics endpoint on port 9464 inside the Compose network, without publishing it on the host. The normal API port does not serve metrics. Only use this configuration on a trusted local Docker network; do not expose port 9464 publicly. For production, provide authenticated, encrypted access and a deployment-specific monitoring setup. Stop the stack without deleting data using the same Compose files and profiles with `stop`.

### Render deployment

The two monitoring services track `monitoring-grafana`. Use a pull request and keep Render on **After CI Checks Pass**. The `monitoring-images` job builds both pinned images and checks the Prometheus configuration, anonymous access denial, dashboard provisioning and a query through Grafana. Run the same check locally with `bash monitoring/render/check-images.sh` from the repository root.

Before upgrading, confirm recent snapshots for both disks. After deployment, sign in and check the **Book Activity API** dashboard and the Prometheus target. Keep the existing disks and service settings. If a database migration prevents rollback, restore the pre-upgrade snapshot with the previous image during a maintenance window.

`monitoring/render/render.yaml` defines private Prometheus and a Grafana web service in Frankfurt, each with a 1 GB persistent disk. Prometheus scrapes the existing Book Activity API over its Render private-network hostname on port 9464. The Blueprint refers to the existing service by name; update it if the service is renamed. Grafana provisions the dashboard from the image and a private Prometheus datasource. The generated Grafana admin password is a service environment variable in Render; keep it private.

After deploying the updated API, enable the dedicated metrics listener on the existing API service by setting `Monitoring__Enabled=true`, `Monitoring__Port=9464`, and `ASPNETCORE_URLS=http://+:8080;http://+:9464`. Check the service's existing listener settings before applying these values. Port 9464 must be reachable only via Render's private network, not through the public endpoint. Do not use a free API instance: free web services cannot receive private-network requests. Verify the Prometheus target is up and that the Grafana dashboard receives samples after deployment. Grafana should be restricted to trusted administrators and secured with strong credentials.
