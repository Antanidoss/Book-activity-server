using BookActivity.Application.Implementation.Services;
using BookActivity.Application.Interfaces.Services;
using BookActivity.Shared.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Application
{
    public sealed class ModuleConfiguration : IModuleConfiguration
    {
        public IServiceCollection ConfigureDI(IServiceCollection services, IConfiguration Configuration)
        {
            AddAutoMapper(services);
            AddServices(services);

            return services;
        }

        private void AddServices(IServiceCollection services)
        {
            services.AddScoped<IActiveBookService, ActiveBookService>();
            services.AddScoped<IBookService, BookService>();
            services.AddScoped<IAppUserService, AppUserService>();
            services.AddScoped<IBookNoteService, BookNoteService>();
            services.AddScoped<IAuthorService, AuthorService>();
            services.AddScoped<IBookOpinionService, BookOpinionService>();
            services.AddScoped<IActiveBookStatisticService, ActiveBookStatisticService>();
            services.AddScoped<IUserNotificationService, UserNotificationService>();
            services.AddScoped<IOcrService, OcrService>();
        }

        private void AddAutoMapper(IServiceCollection services)
        {
            services.AddAutoMapper(_ => { }, typeof(ModuleConfiguration).Assembly);
        }
    }
}
