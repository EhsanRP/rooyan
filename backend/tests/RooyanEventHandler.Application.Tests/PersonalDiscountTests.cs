using Microsoft.EntityFrameworkCore;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Discounts;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Limits;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Personal-discount targeting: Telegram usernames match case-insensitively
/// (with or without @) and unknown users fail with NotFound.
/// </summary>
public sealed class PersonalDiscountTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _adminBotId = Guid.NewGuid();
    private readonly Guid _clientBotId = Guid.NewGuid();
    private readonly ICurrentContext _ctx = Substitute.For<ICurrentContext>();
    private readonly IDateTime _clock = Substitute.For<IDateTime>();
    private readonly IFeatureLimitService _limits;

    public PersonalDiscountTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        _ctx.BotInstanceId.Returns(_adminBotId);
        _ctx.ActorType.Returns(ActorType.BotAdmin);
        _ctx.ActorId.Returns(Guid.NewGuid().ToString());
        _clock.UtcNow.Returns(DateTimeOffset.UtcNow);
        _limits = new FeatureLimitService(_db, new PlanEnforcementOptions());

        _db.BotInstances.Add(new BotInstance
        {
            Id = _adminBotId, BotUsername = "admin_bot_x",
            Status = BotInstanceStatus.Active
        });
        _db.BotInstances.Add(new BotInstance
        {
            Id = _clientBotId, BotUsername = "client_bot_x",
            AdminBotInstanceId = _adminBotId, Status = BotInstanceStatus.Active
        });
        _db.BotUsers.Add(new BotUser
        {
            BotInstanceId = _clientBotId, TelegramUserId = 4242,
            Username = "lockhid", FirstName = "L", LastName = "H"
        });
        _db.SaveChanges();
    }

    [Theory]
    [InlineData("lockhid")]
    [InlineData("@lockhid")]
    [InlineData("LockHid")]
    [InlineData("@LOCKHID")]
    [InlineData("  lockhid  ")]
    public async Task Username_Matches_CaseInsensitively(string input)
    {
        var id = await new CreatePersonalDiscountHandler(_db, _ctx, _clock, _limits).Handle(
            new CreatePersonalDiscountCommand
            {
                Username = input, Code = "PERS" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
                DiscountType = DiscountValueType.FixedAmount, Value = 10_000
            }, CancellationToken.None);

        Assert.NotEqual(Guid.Empty, id);
    }

    [Fact]
    public async Task UnknownUsername_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new CreatePersonalDiscountHandler(_db, _ctx, _clock, _limits).Handle(
                new CreatePersonalDiscountCommand
                {
                    Username = "ghost_user_xyz", Code = "GHOST1",
                    DiscountType = DiscountValueType.FixedAmount, Value = 10_000
                }, CancellationToken.None));
    }

    public void Dispose() => _db.Dispose();
}
