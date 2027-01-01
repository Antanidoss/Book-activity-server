using BookActivity.Api.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Swagger;

namespace BookActivity.Domain.Test;

[NonParallelizable]
public class SwaggerTests
{
    [Test]
    public void GeneratesReaderUploadDocument()
    {
        var services = WebApplication.CreateBuilder().Services;
        services.AddLogging();
        services.AddControllers().AddApplicationPart(typeof(ReaderFileController).Assembly);
        services.AddSwaggerGen(options => options.SwaggerDoc("v1", new OpenApiInfo { Title = "BookActivity.Api", Version = "v1" }));
        using var provider = services.BuildServiceProvider();

        var document = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var upload = document.Paths["/api/reader"].Operations[HttpMethod.Post];
        Assert.That(upload.RequestBody.Content.ContainsKey("multipart/form-data"), Is.True);
        var properties = upload.RequestBody.Content["multipart/form-data"].Schema.Properties;
        Assert.That(properties.Keys, Does.Contain("bookId"));
        Assert.That(properties.Keys, Does.Contain("file"));
    }
}

