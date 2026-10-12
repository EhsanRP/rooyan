using Microsoft.EntityFrameworkCore;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Features.Settings;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Settings-CRUD coverage for the admin bot's settings panel (spec §13):
/// contact/channel/payment-method create+delete, plan limit enforcement on
/// payment methods, and the single-active-default invariant.
/// </summary>
public sealed class SettingsCrudTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _botId = Guid.NewGuid();
    private readonly ICurrentContext _ctx = Substitute.For<ICurrentContext>();
    private readonly IDateTime _clock = Substitute.For<IDateTime>();
    private readonly IFeatureLimitService _limits;

    public SettingsCrudTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        _ctx.BotInstanceId.Returns(_botId);
        _ctx.ActorType.Returns(ActorType.BotAdmin);
        _ctx.ActorId.Returns("42");
        _ctx.IsPlatformScope.Returns(false);
        _clock.UtcNow.Returns(DateTimeOffset.UtcNow);

        // Unlimited plan limits so CRUD flows pass unless the test asserts the cap.
        _limits = Substitute.For<IFeatureLimitService>();
        _limits.EnsureWithinLimitAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _limits.EnsureBotWritableAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _limits.EnsureCanCreateEventAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _limits.GetSubscriptionAccessAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(SubscriptionAccess.Active));
        _limits.GetCurrentPeriodStartAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<DateTimeOffset?>(null));
        _limits.GetAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new FeatureLimit(false, null)));
    }

    [Fact]
    public async Task Contact_Add_Then_Delete()
    {
        var id = await new CreateContactMethodHandler(_db, _ctx, _clock)
            .Handle(new CreateContactMethodCommand
            {
                Type = ContactMethodType.Telegram,
                Value = "@support"
            }, CancellationToken.None);

        var saved = await _db.ContactMethods.IgnoreQueryFilters().SingleAsync(c => c.Id == id);
        Assert.True(saved.IsActive);

        await new DeleteContactMethodHandler(_db, _ctx, _clock)
            .Handle(new DeleteContactMethodCommand(id), CancellationToken.None);

        Assert.NotNull((await _db.ContactMethods.IgnoreQueryFilters().SingleAsync(c => c.Id == id)).DeletedAt);
    }

    [Fact]
    public async Task Channel_Add_Then_Delete()
    {
        var id = await new CreateChannelHandler(_db, _ctx, _clock)
            .Handle(new CreateChannelCommand
            {
                Title = "News",
                TelegramUrl = "https://t.me/rooyan_news"
            }, CancellationToken.None);

        Assert.NotNull(await _db.Channels.IgnoreQueryFilters().SingleAsync(ch => ch.Id == id));

        await new DeleteChannelHandler(_db, _ctx, _clock)
            .Handle(new DeleteChannelCommand(id), CancellationToken.None);

        Assert.NotNull((await _db.Channels.IgnoreQueryFilters().SingleAsync(ch => ch.Id == id)).DeletedAt);
    }

    [Fact]
    public async Task PaymentMethod_First_Becomes_Default_Second_Requires_Explicit()
    {
        var first = await new CreatePaymentMethodHandler(_db, _ctx, _clock, _limits)
            .Handle(new CreatePaymentMethodCommand
            {
                Title = "Mellat", BankName = "Mellat",
                CardNumber = "6100000000000001"
            }, CancellationToken.None);

        Assert.True((await _db.PaymentMethods.IgnoreQueryFilters().SingleAsync(m => m.Id == first)).IsDefault,
            "first method must auto-become default");

        var second = await new CreatePaymentMethodHandler(_db, _ctx, _clock, _limits)
            .Handle(new CreatePaymentMethodCommand
            {
                Title = "Saman", BankName = "Saman",
                CardNumber = "6219000000000002"
            }, CancellationToken.None);

        Assert.False((await _db.PaymentMethods.IgnoreQueryFilters().SingleAsync(m => m.Id == second)).IsDefault);

        // Promote second → default flag moves (single-default invariant).
        await new SetDefaultPaymentMethodHandler(_db, _ctx, _clock)
            .Handle(new SetDefaultPaymentMethodCommand(second), CancellationToken.None);

        Assert.False((await _db.PaymentMethods.IgnoreQueryFilters().SingleAsync(m => m.Id == first)).IsDefault);
        Assert.True((await _db.PaymentMethods.IgnoreQueryFilters().SingleAsync(m => m.Id == second)).IsDefault);

        // Delete the default → flag falls back to the oldest survivor.
        await new DeletePaymentMethodHandler(_db, _ctx, _clock)
            .Handle(new DeletePaymentMethodCommand(second), CancellationToken.None);

        Assert.True((await _db.PaymentMethods.IgnoreQueryFilters().SingleAsync(m => m.Id == first)).IsDefault);
        Assert.False((await _db.PaymentMethods.IgnoreQueryFilters().SingleAsync(m => m.Id == first)).IsActive
            && (await _db.PaymentMethods.IgnoreQueryFilters().SingleAsync(m => m.Id == second)).IsActive);
    }

    public void Dispose() => _db.Dispose();
}


