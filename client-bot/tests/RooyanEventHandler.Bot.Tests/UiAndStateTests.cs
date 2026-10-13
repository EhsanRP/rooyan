using RooyanEventHandler.Bot.State;
using Xunit;

namespace RooyanEventHandler.Bot.Tests;

/// <summary>Persian UX mapping helpers used by the event screens.</summary>
public sealed class UiTests
{
    [Theory]
    [InlineData("EventFull", "ظرفیت تکمیل است")]
    [InlineData("EventCancelled", "رویداد لغو شده است")]
    [InlineData("EventCompleted", "رویداد به پایان رسیده است")]
    [InlineData("InsufficientRemainingCapacity", "ظرفیت کافی برای این تعداد نیست")]
    public void ReasonText_Maps_Known_Codes(string code, string expected)
        => Assert.Equal(expected, Ui.ReasonText(code));

    [Fact]
    public void ReasonText_Falls_Back_For_Unknown()
        => Assert.Equal("ثبت‌نام در دسترس نیست", Ui.ReasonText(null));

    [Theory]
    [InlineData(0, "0")]
    [InlineData(1000000, "1,000,000")]
    [InlineData(250000, "250,000")]
    public void FormatPrice_Groups_Thousands(long rial, string expected)
        => Assert.Equal(expected, Ui.FormatPrice(rial));

    [Theory]
    [InlineData("نگار عمرانی", "نگار", "عمرانی")]
    [InlineData("نگار عمرانی خو", "نگار عمرانی", "خو")]
    [InlineData("  احسان   رستمی‌پور  ", "احسان", "رستمی‌پور")]
    public void SplitFullName_Splits_Last_Token_As_LastName(string input, string first, string last)
        => Assert.Equal((first, last), Ui.SplitFullName(input));

    [Theory]
    [InlineData("نگار")]
    [InlineData("")]
    [InlineData("   ")]
    public void SplitFullName_Single_Token_Has_No_LastName(string input)
        => Assert.Null(Ui.SplitFullName(input).Last);
}

/// <summary>Conversation store lifecycle (spec §9.1 cancel semantics rely on Clear).</summary>
public sealed class ConversationStoreTests
{
    [Fact]
    public void For_Returns_Same_Instance_Per_Chat()
    {
        var store = new ConversationStore();
        var a = store.For(100);
        var b = store.For(100);

        Assert.Same(a, b);
    }

    [Fact]
    public void Clear_Resets_State()
    {
        var store = new ConversationStore();
        var c = store.For(200);
        c.Step = FlowStep.Receipt;
        c.InvoiceId = Guid.NewGuid();

        store.Clear(200);
        var fresh = store.For(200);

        Assert.Equal(FlowStep.None, fresh.Step);
        Assert.Equal(Guid.Empty, fresh.InvoiceId);
    }
}
