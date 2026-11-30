using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Moq;
using BookActivity.Domain.Interfaces;

namespace BookActivity.Domain.Test;

public class SubscriptionModelTests
{
    [Test]
    public void BothUserRelationshipsUseTheSameSubscriptionEntity()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["DbProvider"] = "PostgresSQL",
            ["UseSqlLogs"] = "false",
            ["ConnectionStrings:PostgresSQL"] = "Host=localhost;Database=test;Username=test;Password=test"
        }).Build();
        using var context = new BookActivityContext(Mock.Of<IMediatorHandler>(), configuration);
        var user = context.Model.FindEntityType(typeof(AppUser))!;
        var incoming = user.FindNavigation(nameof(AppUser.Subscribers))!;
        var outgoing = user.FindNavigation(nameof(AppUser.Subscriptions))!;

        Assert.Multiple(() =>
        {
            Assert.That(incoming.TargetEntityType.ClrType, Is.EqualTo(typeof(Subscription)));
            Assert.That(outgoing.TargetEntityType.ClrType, Is.EqualTo(typeof(Subscription)));
            Assert.That(incoming.ForeignKey.Properties.Single().Name, Is.EqualTo(nameof(Subscription.SubscribedUserId)));
            Assert.That(outgoing.ForeignKey.Properties.Single().Name, Is.EqualTo(nameof(Subscription.UserIdWhoSubscribed)));
            Assert.That(context.Model.GetEntityTypes().Any(e => e.ClrType.Name == "Subscriber"), Is.False);
        });
    }

    [Test]
    public void BothDirectionsQuerySubscriptionsTable()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["DbProvider"] = "PostgresSQL",
            ["UseSqlLogs"] = "false",
            ["ConnectionStrings:PostgresSQL"] = "Host=localhost;Database=test;Username=test;Password=test"
        }).Build();
        using var context = new BookActivityContext(Mock.Of<IMediatorHandler>(), configuration);
        var userId = Guid.NewGuid();
        var followers = context.Users.Where(u => u.Id == userId).SelectMany(u => u.Subscribers).ToQueryString();
        var following = context.Users.Where(u => u.Id == userId).SelectMany(u => u.Subscriptions).ToQueryString();
        Assert.Multiple(() =>
        {
            Assert.That(followers, Does.Contain("\"Subscriptions\"").And.Contain("\"SubscribedUserId\""));
            Assert.That(following, Does.Contain("\"Subscriptions\"").And.Contain("\"UserIdWhoSubscribed\""));
        });
    }
}
