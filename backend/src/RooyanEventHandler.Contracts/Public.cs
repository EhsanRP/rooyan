using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Contracts.Public;
/// <summary>Contact entry rendered in the bot's "contact us" section.</summary>
public sealed record ContactMethodDto(
    Guid Id,
    ContactMethodType Type,
    string Value,
    string? DisplayLabel);

/// <summary>Promoted channel link.</summary>
public sealed record ChannelDto(Guid Id, string Title, string TelegramUrl);

