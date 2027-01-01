using BookActivity.Api.Telegram;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task TelegramBotSchedulesOnlyConfiguredJobsInUtc(bool publish)
    {
        using var api = new TelegramBackchannel { Updates = null };
        api.Config["Telegram:PublishToChannel"] = publish.ToString();
        await WithApi(async (_, services) =>
        {
            using var connection = services.GetRequiredService<JobStorage>().GetConnection();
            var jobs = connection.GetRecurringJobs().ToDictionary(job => job.Id);
            Assert.That(jobs.Values.All(job => job.TimeZoneId == TimeZoneInfo.Utc.Id), Is.True);
            const string notifications = "telegram-notifications";
            Assert.That(jobs[notifications].Cron, Is.EqualTo(Cron.Minutely()));
            Assert.That(jobs["telegram-reminders"].Cron, Is.EqualTo(Cron.Daily(17)));
            Assert.That(jobs["telegram-weekly"].Cron, Is.EqualTo(Cron.Weekly(DayOfWeek.Monday, 9)));
            Assert.That(jobs.ContainsKey("telegram-channel"), Is.EqualTo(publish));
            if (publish)
            {
                Assert.That(jobs["telegram-channel"].Cron, Is.EqualTo(Cron.Daily(10)));
            }

            services.GetRequiredService<IRecurringJobManager>().Trigger(notifications);
            var id = connection.GetRecurringJobs().Single(job => job.Id == notifications).LastJobId;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            while (api.Offsets.IsEmpty || connection.GetStateData(id)?.Name != "Succeeded")
            {
                await Task.Delay(100, timeout.Token);
            }
        }, host => host.ConfigureAppConfiguration(config => config.AddConfiguration(api.Config))
            .ConfigureServices(services => services.AddHttpClient(nameof(TelegramBot))
                .ConfigurePrimaryHttpMessageHandler(() => api)));
    }
}
