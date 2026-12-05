using System.Collections.Concurrent;
using System.Diagnostics;
using BookActivity.Common.Test;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces.Hubs;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Infrastructure.Data.Outbox;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using Newtonsoft.Json.Linq;

namespace BookActivity.Domain.Test;

public class DeliveryAndCatalogTests : BaseTest
{
    protected override void ConfigureServices(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Singleton(Mock.Of<INotificationsHub>()));

    [TestCase(false)]
    [TestCase(true)]
    public async Task CatalogUsesBatchedSqlAndWorksWithoutRequestingIds(bool guest)
    {
        await WithServicesAsync(async (services, db) =>
        {
            for (var i = 0; i < 8; i++)
            {
                var book = await DbDataCreator.CreateBookAsync(db, title: $"Book {i}", authorIds: Array.Empty<Guid>(), categoryIds: Array.Empty<Guid>());
                db.BookOpinions.Add(new BookOpinion(4, "review", _currentUser.Id, book.Id));
                db.ActiveBooks.Add(new ActiveBook(100, 0, book.Id, _currentUser.Id));
            }

            await db.SaveChangesAsync();
            if (guest)
                _currentUser = null;
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            using var commands = new SqlCounter(db.Database.GetDbConnection().Database);
            var result = await executor.ExecuteAsync(
                "{ books(take: 10) { items { averageRating bookOpinionsCount isActiveBook hasOpinion } } }");
            using var output = new MemoryStream();
            var writer = System.IO.Pipelines.PipeWriter.Create(output);
            await HotChocolate.Transport.Formatters.JsonResultFormatter.Default.FormatAsync(result, writer, default, default);
            await writer.FlushAsync();
            var json = JObject.Parse(System.Text.Encoding.UTF8.GetString(output.ToArray()));
            await result.DisposeAsync();
            Assert.That(json["errors"], Is.Null, json.ToString());
            var books = (JArray)json["data"]["books"]["items"];
            Assert.That(books, Has.Count.EqualTo(8));
            foreach (var book in books)
            {
                Assert.That((float)book["averageRating"], Is.EqualTo(4));
                Assert.That((int)book["bookOpinionsCount"], Is.EqualTo(1));
                Assert.That((bool)book["isActiveBook"], Is.EqualTo(!guest));
                Assert.That((bool)book["hasOpinion"], Is.EqualTo(!guest));
            }

            Assert.That(commands.Count, Is.InRange(1, 3), "SQL query count must not grow per book/field.");
        });
    }

    private sealed class SqlCounter : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object>>, IDisposable
    {
        private readonly string _database;
        private readonly List<IDisposable> _subscriptions = new();
        private readonly IDisposable _all;
        private int _count;
        public int Count => _count;
        public SqlCounter(string database)
        {
            _database = database;
            _all = DiagnosticListener.AllListeners.Subscribe(this);
        }
        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "Microsoft.EntityFrameworkCore")
                _subscriptions.Add(listener.Subscribe(this));
        }
        public void OnNext(KeyValuePair<string, object> value)
        {
            if (value.Value is CommandExecutedEventData data && data.Command.Connection?.Database == _database)
                Interlocked.Increment(ref _count);
        }
        public void OnCompleted()
        {
        }
        public void OnError(Exception error)
        {
        }
        public void Dispose()
        {
            _all.Dispose();
            foreach (var subscription in _subscriptions)
                subscription.Dispose();
        }
    }
}
