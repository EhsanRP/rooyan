using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;
using NSubstitute;
using RooyanEventHandler.Application.Features.Users;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>/start upsert behavior (spec §21): create-on-first, refresh-on-return,
/// Telegram block resets, admin blocks untouched.</summary>
public sealed class UserStartTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _botId = Guid.NewGuid();
    private readonly ICurrentContext _ctx = Substitute.For<ICurrentContext>();
    private readonly IDateTime _clock = Substitute.For<IDateTime>();

    public UserStartTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        _ctx.BotInstanceId.Returns(_botId);
        _ctx.ActorType.Returns(Domain.Enums.ActorType.System);
        _clock.UtcNow.Returns(DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task First_Start_Creates_User_Second_Refreshes_Without_Duplicate()
    {
        var handler = new UserStartHandler(_db, _ctx, _clock);

        var first = await handler.Handle(new UserStartCommand
        {
            TelegramUserId = 555, FirstName = "Ali", LastName = "Rezaei", Username = "ali_r"
        }, CancellationToken.None);

        Assert.True(first.Created);

        var second = await handler.Handle(new UserStartCommand
        {
            TelegramUserId = 555, FirstName = "Ali", LastName = "Rezaei", Username = "ali_new"
        }, CancellationToken.None);

        Assert.False(second.Created);
        Assert.Equal(first.BotUserId, second.BotUserId);

        var user = await _db.BotUsers.SingleAsync(u => u.Id == first.BotUserId);
        Assert.Equal("ali_new", user.Username);
        Assert.NotNull(user.LastStartedAt);
    }

    [Fact]
    public async Task Start_Clears_Telegram_Block_But_Never_Admin_Block()
    {
        var handler = new UserStartHandler(_db, _ctx, _clock);

        var result = await handler.Handle(new UserStartCommand
        {
            TelegramUserId = 777, FirstName = "Sara"
        }, CancellationToken.None);

        var user = await _db.BotUsers.SingleAsync(u => u.Id == result.BotUserId);
        user.IsTelegramBlocked = true;
        user.IsAdminBlocked = true;
        await _db.SaveChangesAsync();

        await handler.Handle(new UserStartCommand { TelegramUserId = 777 }, CancellationToken.None);

        Assert.False(user.IsTelegramBlocked); // /start resets Telegram block (spec §21)
        Assert.True(user.IsAdminBlocked);     // admin block NEVER resets (spec §21)
    }

    public void Dispose() => _db.Dispose();
}
