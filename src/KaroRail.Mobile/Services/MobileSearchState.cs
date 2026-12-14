using KaroRail.Core.Models;

namespace KaroRail.Mobile.Services;

public sealed class MobileSearchState
{
    public Station FromStation { get; set; } = new(1, "تهران", "TEHRAN", "ایستگاه های پردد", true);
    public Station ToStation { get; set; } = new(255, "شیراز", "SHIRAZ", "ایستگاه های پردد", true);
    public string GoDate { get; set; } = string.Empty;
    public int Passengers { get; set; } = 1;
    public TicketType TicketType { get; set; } = TicketType.Family;
    public TrainSearchResult? LastResult { get; set; }
}
