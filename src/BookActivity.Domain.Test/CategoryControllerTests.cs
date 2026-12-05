using BookActivity.Api.Controllers;
using BookActivity.Common.Test;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MediatR;

namespace BookActivity.Domain.Test;

public class CategoryControllerTests : BaseTest
{
    [Test]
    public async Task Add_RejectsNullCharactersAndPreservesExistingCategories()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var controller = new CategoryController(services.GetRequiredService<ISender>());
            Assert.That(await controller.Add(new()
            {
                Title = "Existing"
            }, default), Is.InstanceOf<OkObjectResult>());
            var rejected = await controller.Add(new()
            {
                Title = "bad\0title"
            }, default);
            Assert.That(rejected, Is.InstanceOf<BadRequestObjectResult>());
            Assert.That(await db.Categories.CountAsync(), Is.EqualTo(1));
            Assert.That((await db.Categories.SingleAsync()).Title, Is.EqualTo("Existing"));
            Assert.That(await controller.Add(new()
            {
                Title = new string('a', 100)
            }, default), Is.InstanceOf<OkObjectResult>());
        });
    }

    [Test]
    public async Task Add_TrimsAndReusesTitle_AndRejectsEmpty()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var controller = new CategoryController(services.GetRequiredService<ISender>());
            var first = await controller.Add(new()
            {
                Title = " Fantasy "
            }, default);
            var second = await controller.Add(new()
            {
                Title = "fantasy"
            }, default);
            var invalid = await controller.Add(new()
            {
                Title = "  "
            }, default);
            Assert.That(first, Is.InstanceOf<OkObjectResult>());
            Assert.That(second, Is.InstanceOf<OkObjectResult>());
            Assert.That(invalid, Is.InstanceOf<BadRequestObjectResult>());
            Assert.That(await db.Categories.CountAsync(), Is.EqualTo(1));
            Assert.That((await db.Categories.SingleAsync()).Title, Is.EqualTo("Fantasy"));
        });
    }
}
