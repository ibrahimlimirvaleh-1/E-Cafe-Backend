namespace ECafe.Application.Services.Orders;

public static class OrderItemCancellationTexts
{
    public const string Title = "Məhsul üzrə ləğv yeniləndi";
    /// <summary>Qismən ləğvi bütöv sifarişin ləğvi kimi təqdim etmədən sabit bildiriş şablonu verir.</summary>
    public static string Message(int orderId) => $"#{orderId} nömrəli sifarişin seçilmiş məhsullarında ləğv məlumatı yeniləndi.";
}
