namespace OnlineStore.Models.ViewModels;

/// <summary>What the "Invite a seller or a driver" card shows on the seller and driver earnings pages.</summary>
public class InviteCardModel
{
    /// <summary>Link that opens the seller sign-up, and the same for a driver.</summary>
    public string SellerUrl { get; set; } = "";
    public string DriverUrl { get; set; } = "";
    public decimal SellerBonus { get; set; }
    public decimal DriverBonus { get; set; }
    public decimal MinOrder { get; set; }
    public int Joined { get; set; }
    public int Rewarded { get; set; }
    public decimal Earned { get; set; }
}
