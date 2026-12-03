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

            return services;
        }

        private void AddAutoMapper(IServiceCollection services)
        {
            services.AddAutoMapper(_ => { }, typeof(ModuleConfiguration).Assembly);
        }
    }
}
