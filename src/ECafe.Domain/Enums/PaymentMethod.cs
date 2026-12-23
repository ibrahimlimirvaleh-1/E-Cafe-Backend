using System.ComponentModel;

namespace ECafe.Domain.Enums
{
    public enum PaymentMethod
    {
        [Description("Nağd ödəniş")]
        Cash = 1,

        [Description("Kartla ödəniş")]
        Card = 2,

        [Description("Onlayn ödəniş")]
        Online = 3,

        [Description("Köçürmə ilə ödəniş")]
        BankTransfer = 4
    }
}
