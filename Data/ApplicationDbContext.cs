using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Models;

namespace OnlineStore.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
    public DbSet<PaymentRefund> PaymentRefunds => Set<PaymentRefund>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<Coupon> Coupons => Set<Coupon>();
    public DbSet<SellerPayout> SellerPayouts => Set<SellerPayout>();
    public DbSet<ReferralReward> ReferralRewards => Set<ReferralReward>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<DeliveryProfile> DeliveryProfiles => Set<DeliveryProfile>();
    public DbSet<DeliveryRate> DeliveryRates => Set<DeliveryRate>();
    public DbSet<CartCoupon> CartCoupons => Set<CartCoupon>();
    public DbSet<OrderCoupon> OrderCoupons => Set<OrderCoupon>();
    public DbSet<OrderSellerDiscount> OrderSellerDiscounts => Set<OrderSellerDiscount>();
    public DbSet<Courier> Couriers => Set<Courier>();
    public DbSet<SellerCourier> SellerCouriers => Set<SellerCourier>();
    public DbSet<DeliveryJob> DeliveryJobs => Set<DeliveryJob>();
    public DbSet<WishlistItem> WishlistItems => Set<WishlistItem>();
    public DbSet<ReturnRequest> ReturnRequests => Set<ReturnRequest>();
    public DbSet<MarketplaceSetting> MarketplaceSettings => Set<MarketplaceSetting>();
    public DbSet<StockAlert> StockAlerts => Set<StockAlert>();
    public DbSet<SavedAddress> SavedAddresses => Set<SavedAddress>();
    public DbSet<ProductReport> ProductReports => Set<ProductReport>();
    public DbSet<AdminAction> AdminActions => Set<AdminAction>();
    public DbSet<Banner> Banners => Set<Banner>();
    public DbSet<BannerImage> BannerImages => Set<BannerImage>();
    public DbSet<BannerStat> BannerStats => Set<BannerStat>();
    public DbSet<BannerRequest> BannerRequests => Set<BannerRequest>();
    public DbSet<BannerRequestItem> BannerRequestItems => Set<BannerRequestItem>();
    public DbSet<FlashSale> FlashSales => Set<FlashSale>();
    public DbSet<CharityCampaign> CharityCampaigns => Set<CharityCampaign>();
    public DbSet<CharityUpdate> CharityUpdates => Set<CharityUpdate>();
    public DbSet<CharityDonation> CharityDonations => Set<CharityDonation>();
    public DbSet<GiftCard> GiftCards => Set<GiftCard>();
    public DbSet<GiftCardEntry> GiftCardEntries => Set<GiftCardEntry>();
    public DbSet<GiftCardPurchase> GiftCardPurchases => Set<GiftCardPurchase>();
    public DbSet<Bundle> Bundles => Set<Bundle>();
    public DbSet<BundleItem> BundleItems => Set<BundleItem>();
    public DbSet<PointsTransaction> PointsTransactions => Set<PointsTransaction>();
    public DbSet<Giveaway> Giveaways => Set<Giveaway>();
    public DbSet<GiveawayPrize> GiveawayPrizes => Set<GiveawayPrize>();
    public DbSet<GiveawayEntry> GiveawayEntries => Set<GiveawayEntry>();
    public DbSet<ProductQuestion> ProductQuestions => Set<ProductQuestion>();
    public DbSet<StoreFollow> StoreFollows => Set<StoreFollow>();
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(e =>
        {
            e.Property(u => u.SellerStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(u => u.DriverStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(u => u.VehicleType).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(u => u.ReferralCode).IsUnique().HasFilter("[ReferralCode] IS NOT NULL");
            e.HasIndex(u => u.LoginPhone).IsUnique().HasFilter("[LoginPhone] IS NOT NULL");
            e.HasIndex(u => u.ReferredById);
        });

        builder.Entity<AdminAction>(e =>
        {
            e.HasIndex(a => a.AtUtc);
            e.HasIndex(a => new { a.UserId, a.AtUtc });
            e.HasIndex(a => new { a.Section, a.AtUtc });
        });

        builder.Entity<Banner>().HasIndex(b => new { b.IsActive, b.SortOrder });
        builder.Entity<BannerImage>().HasIndex(i => new { i.BannerId, i.SortOrder });
        builder.Entity<BannerImage>().HasOne(i => i.Banner).WithMany(b => b.Images).HasForeignKey(i => i.BannerId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<BannerStat>().HasIndex(s => new { s.BannerId, s.BannerImageId, s.Day }).IsUnique();
        builder.Entity<BannerStat>().HasIndex(s => new { s.SellerId, s.Day });
        builder.Entity<BannerStat>().HasOne(s => s.Banner).WithMany().HasForeignKey(s => s.BannerId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<BannerRequest>().HasIndex(r => new { r.Status, r.CreatedAtUtc });
        builder.Entity<BannerRequest>().HasIndex(r => new { r.SellerId, r.Status });
        builder.Entity<BannerRequest>().HasOne(r => r.Seller).WithMany().HasForeignKey(r => r.SellerId).OnDelete(DeleteBehavior.NoAction);
        builder.Entity<BannerRequest>().HasOne(r => r.Banner).WithMany().HasForeignKey(r => r.BannerId).OnDelete(DeleteBehavior.SetNull);
        builder.Entity<BannerRequest>().HasOne(r => r.FeePayout).WithMany(p => p.BannerFees).HasForeignKey(r => r.FeePayoutId).OnDelete(DeleteBehavior.NoAction);
        builder.Entity<BannerRequest>().HasMany(r => r.Items).WithOne(i => i.Request).HasForeignKey(i => i.BannerRequestId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<BannerRequestItem>().HasOne(i => i.Product).WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.NoAction);
        builder.Entity<BannerRequestItem>().HasIndex(i => i.ProductId);
        // A removed product must not remove the picture: the picture then just has no product link.
        builder.Entity<BannerImage>().HasOne(i => i.Product).WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.SetNull);

        builder.Entity<CharityCampaign>(e =>
        {
            e.HasIndex(c => new { c.IsActive, c.CreatedAtUtc });
            e.HasMany(c => c.Updates).WithOne(u => u.Campaign).HasForeignKey(u => u.CharityCampaignId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.Donations).WithOne(d => d.Campaign).HasForeignKey(d => d.CharityCampaignId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<CharityDonation>(e =>
        {
            e.HasIndex(d => new { d.CharityCampaignId, d.Status });
            e.HasIndex(d => d.DonorId);
            e.HasOne(d => d.Donor).WithMany().HasForeignKey(d => d.DonorId).OnDelete(DeleteBehavior.Cascade);
        });
        // Counting what a product sold ("popular", best sellers) reads only this small index instead of the whole table of order lines.
        builder.Entity<OrderItem>().HasIndex(i => new { i.ProductId, i.FulfilmentStatus }).IncludeProperties(i => i.Quantity);
        builder.Entity<Order>().HasIndex(o => o.CreatedAtUtc);

        builder.Entity<GiftCard>(e =>
        {
            e.HasIndex(c => c.Code).IsUnique();
            e.HasIndex(c => c.BuyerId);
            e.HasMany(c => c.Entries).WithOne(x => x.GiftCard).HasForeignKey(x => x.GiftCardId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<GiftCardEntry>(e =>
        {
            e.HasOne(x => x.Order).WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<GiftCardPurchase>(e =>
        {
            e.HasIndex(p => new { p.Status, p.CreatedAtUtc });
            e.HasOne(p => p.Buyer).WithMany().HasForeignKey(p => p.BuyerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(p => p.GiftCard).WithMany().HasForeignKey(p => p.GiftCardId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<Order>().HasOne(o => o.GiftCard).WithMany().HasForeignKey(o => o.GiftCardId).OnDelete(DeleteBehavior.NoAction);

        builder.Entity<Bundle>(e =>
        {
            e.HasIndex(b => b.SellerId);
            e.HasOne(b => b.Seller).WithMany().HasForeignKey(b => b.SellerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(b => b.Items).WithOne(i => i.Bundle).HasForeignKey(i => i.BundleId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<BundleItem>(e =>
        {
            e.HasIndex(i => new { i.BundleId, i.ProductId }).IsUnique();
            e.HasOne(i => i.Product).WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<FlashSale>(e =>
        {
            e.HasIndex(f => new { f.StartsAtUtc, f.EndsAtUtc });
            e.HasMany(f => f.Products).WithOne(p => p.FlashSale).HasForeignKey(p => p.FlashSaleId).OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<Giveaway>(e =>
        {
            e.Property(g => g.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(g => g.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(g => new { g.Status, g.EndsAtUtc });
            e.HasIndex(g => new { g.SellerId, g.Status });
            e.HasOne(g => g.Seller).WithMany().HasForeignKey(g => g.SellerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(g => g.Prizes).WithOne(p => p.Giveaway).HasForeignKey(p => p.GiveawayId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(g => g.Entries).WithOne(x => x.Giveaway).HasForeignKey(x => x.GiveawayId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<GiveawayPrize>(e =>
        {
            e.Property(p => p.Type).HasConversion<string>().HasMaxLength(20);
            e.HasOne(p => p.Product).WithMany().HasForeignKey(p => p.ProductId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<GiveawayEntry>(e =>
        {
            e.HasIndex(x => new { x.GiveawayId, x.OrderId }).IsUnique();   // one entry per order and giveaway
            e.HasIndex(x => new { x.BuyerId, x.UsedAtUtc });
            e.HasOne(x => x.Buyer).WithMany().HasForeignKey(x => x.BuyerId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Order).WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Prize).WithMany().HasForeignKey(x => x.PrizeId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<PointsTransaction>(e =>
        {
            e.HasIndex(t => new { t.UserId, t.CreatedAtUtc });
            e.Property(t => t.Reason).HasConversion<string>().HasMaxLength(20);
            e.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(t => t.Order).WithMany().HasForeignKey(t => t.OrderId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<Category>()
            .HasIndex(c => c.CategoryName).IsUnique();

        builder.Entity<Product>(e =>
        {
            // Existing products stay on sale: the column starts as "Approved".
            e.Property(p => p.Approval).HasConversion<string>().HasMaxLength(20).HasDefaultValue(ProductApproval.Approved).HasSentinel((ProductApproval)(-1));
            e.HasIndex(p => p.Approval);
            e.HasOne(p => p.Category).WithMany(c => c.Products)
                .HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(p => p.Seller).WithMany(u => u.Products)
                .HasForeignKey(p => p.SellerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(p => new { p.IsActive, p.CategoryId });
            // The shop window (product list, home page): newest first among the visible products, without sorting all of them every time.
            e.HasIndex(p => new { p.IsActive, p.Approval, p.CreatedAtUtc }).IsDescending(false, false, true);
            // The same for one category ("more in this category", filter by category).
            e.HasIndex(p => new { p.CategoryId, p.IsActive, p.Approval, p.CreatedAtUtc }).IsDescending(false, false, false, true);
            e.ToTable(t => t.HasCheckConstraint("CK_Product_Stock", "[Stock] >= 0"));
        });

        builder.Entity<Cart>()
            .HasIndex(c => c.BuyerId).IsUnique();

        builder.Entity<CartItem>(e =>
        {
            // One line per product and option (no filter: a product without options also appears once).
            e.HasIndex(i => new { i.CartId, i.ProductId, i.ProductVariantId }).IsUnique().HasFilter(null);
            e.HasOne(i => i.Product).WithMany()
                .HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Cascade);
            // Cart lines of a removed option are deleted by the code (SQL Server allows one cascade path only).
            e.HasOne(i => i.Variant).WithMany()
                .HasForeignKey(i => i.ProductVariantId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<Order>(e =>
        {
            e.HasIndex(o => o.OrderNumber).IsUnique();
            e.HasIndex(o => o.Status);
            e.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
            e.HasOne(o => o.Buyer).WithMany()
                .HasForeignKey(o => o.BuyerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(o => o.Items).WithOne(i => i.Order)
                .HasForeignKey(i => i.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(o => o.Payment).WithOne(p => p.Order)
                .HasForeignKey<Payment>(p => p.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(o => o.Transactions).WithOne(t => t.Order)
                .HasForeignKey(t => t.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(o => o.Refunds).WithOne(r => r.Order)
                .HasForeignKey(r => r.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<PaymentRefund>(e =>
        {
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(r => r.Status);
            e.HasIndex(r => r.RefundId).IsUnique();
            e.HasOne(r => r.Transaction).WithMany()
                .HasForeignKey(r => r.PaymentTransactionId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<OrderItem>(e =>
        {
            e.Property(i => i.FulfilmentStatus).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(i => new { i.SellerId, i.FulfilmentStatus });
            // Keep order history: products and sellers with orders cannot be hard-deleted.
            e.HasOne(i => i.Product).WithMany()
                .HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(i => i.Seller).WithMany()
                .HasForeignKey(i => i.SellerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(i => i.Payout).WithMany(p => p.Items)
                .HasForeignKey(i => i.PayoutId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(i => i.Courier).WithMany()
                .HasForeignKey(i => i.CourierId).OnDelete(DeleteBehavior.SetNull);
            // A removed option keeps its name on old orders (VariantName).
            e.HasOne(i => i.Variant).WithMany()
                .HasForeignKey(i => i.ProductVariantId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<ProductVariant>(e =>
        {
            e.HasOne(v => v.Product).WithMany(p => p.Variants)
                .HasForeignKey(v => v.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(v => new { v.ProductId, v.SortOrder });
        });

        builder.Entity<ProductImage>(e =>
        {
            e.HasOne(i => i.Product).WithMany(p => p.Images)
                .HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(i => new { i.ProductId, i.SortOrder });
        });

        builder.Entity<Review>(e =>
        {
            e.HasIndex(r => new { r.ProductId, r.BuyerId }).IsUnique();
            e.HasOne(r => r.Product).WithMany()
                .HasForeignKey(r => r.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(r => r.Buyer).WithMany()
                .HasForeignKey(r => r.BuyerId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_Review_Rating", "[Rating] BETWEEN 1 AND 5"));
        });

        builder.Entity<Coupon>(e =>
        {
            e.HasIndex(c => c.Code).IsUnique();
            e.Property(c => c.Type).HasConversion<string>().HasMaxLength(20);
            e.HasOne(c => c.Seller).WithMany()
                .HasForeignKey(c => c.SellerId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_Coupon_Value", "[Value] > 0 AND ([Type] <> 'Percent' OR [Value] <= 100)"));
        });

        builder.Entity<SellerPayout>(e =>
        {
            e.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(p => new { p.SellerId, p.Status });
            e.HasOne(p => p.Seller).WithMany()
                .HasForeignKey(p => p.SellerId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ReferralReward>(e =>
        {
            e.HasOne(r => r.User).WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Payout).WithMany(p => p.Rewards).HasForeignKey(r => r.PayoutId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(r => new { r.UserId, r.PayoutId });
            // One reward per person per invited partner: the bonus can never be given twice.
            e.HasIndex(r => new { r.UserId, r.FriendId }).IsUnique();
        });

        builder.Entity<Conversation>(e =>
        {
            e.HasIndex(c => new { c.BuyerId, c.SellerId }).IsUnique();
            e.HasIndex(c => new { c.SellerId, c.LastMessageAtUtc });
            e.HasIndex(c => new { c.IsSupport, c.LastMessageAtUtc });
            e.HasOne(c => c.Buyer).WithMany().HasForeignKey(c => c.BuyerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Seller).WithMany().HasForeignKey(c => c.SellerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(c => c.Messages).WithOne(m => m.Conversation).HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ChatMessage>(e =>
        {
            e.HasIndex(m => new { m.ConversationId, m.SentAtUtc });
            e.HasIndex(m => new { m.SenderId, m.SentAtUtc });
            e.HasOne(m => m.Sender).WithMany().HasForeignKey(m => m.SenderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(m => m.Product).WithMany().HasForeignKey(m => m.ProductId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(m => m.Order).WithMany().HasForeignKey(m => m.OrderId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<StockAlert>(e =>
        {
            e.HasIndex(a => new { a.UserId, a.ProductId }).IsUnique();
            e.HasIndex(a => new { a.NotifiedAtUtc, a.ProductId });
            e.HasOne(a => a.User).WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.Product).WithMany().HasForeignKey(a => a.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SavedAddress>(e =>
        {
            e.HasIndex(a => new { a.UserId, a.IsDefault });
            e.HasOne(a => a.User).WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ProductReport>(e =>
        {
            // One report per buyer and product; the open list is read by status and date.
            e.HasIndex(r => new { r.ProductId, r.ReporterId }).IsUnique();
            e.HasIndex(r => new { r.Status, r.CreatedAtUtc });
            e.HasOne(r => r.Product).WithMany().HasForeignKey(r => r.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(r => r.Reporter).WithMany().HasForeignKey(r => r.ReporterId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(r => r.HandledBy).WithMany().HasForeignKey(r => r.HandledById).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<MarketplaceSetting>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.ToTable(t => t.HasCheckConstraint("CK_MarketplaceSetting_Photos", "[MaxProductPhotos] BETWEEN 1 AND 8"));
        });

        builder.Entity<DeliveryProfile>(e =>
        {
            // One profile per seller, and exactly one marketplace profile (SellerId NULL).
            e.HasIndex(d => d.SellerId).IsUnique().HasFilter(null);
            e.HasOne(d => d.Seller).WithMany().HasForeignKey(d => d.SellerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(d => d.Rates).WithOne(r => r.Profile).HasForeignKey(r => r.DeliveryProfileId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<DeliveryRate>(e =>
        {
            e.HasIndex(r => new { r.DeliveryProfileId, r.Province }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("CK_DeliveryRate_Fee", "[Fee] IS NULL OR [Fee] >= 0"));
        });

        builder.Entity<CartCoupon>(e =>
        {
            // One code per store box, and one marketplace code (SellerId NULL), per cart.
            e.HasIndex(c => new { c.CartId, c.SellerId }).IsUnique().HasFilter(null);
            e.HasOne(c => c.Cart).WithMany(c => c.Coupons).HasForeignKey(c => c.CartId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<OrderCoupon>(e =>
        {
            e.HasIndex(c => c.CouponId);
            e.HasOne(c => c.Order).WithMany(o => o.Coupons).HasForeignKey(c => c.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(c => c.Coupon).WithMany().HasForeignKey(c => c.CouponId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(c => c.Seller).WithMany().HasForeignKey(c => c.SellerId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<OrderSellerDiscount>(e =>
        {
            e.HasIndex(d => new { d.OrderId, d.SellerId }).IsUnique();
            e.HasOne(d => d.Order).WithMany(o => o.SellerDiscounts).HasForeignKey(d => d.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(d => d.Seller).WithMany().HasForeignKey(d => d.SellerId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<Courier>(e => e.HasIndex(c => c.Name).IsUnique());

        builder.Entity<SellerCourier>(e =>
        {
            e.HasIndex(c => new { c.SellerId, c.CourierId }).IsUnique();
            e.HasOne(c => c.Seller).WithMany().HasForeignKey(c => c.SellerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(c => c.Courier).WithMany().HasForeignKey(c => c.CourierId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<DeliveryJob>(e =>
        {
            e.Property(j => j.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(j => new { j.Status, j.Province });
            e.HasIndex(j => new { j.DriverId, j.Status });
            e.ToTable(t => t.HasCheckConstraint("CK_DeliveryJob_DriverRating", "[DriverRating] IS NULL OR [DriverRating] BETWEEN 1 AND 5"));
            e.HasOne(j => j.Order).WithMany(o => o.Jobs).HasForeignKey(j => j.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(j => j.Seller).WithMany().HasForeignKey(j => j.SellerId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(j => j.Driver).WithMany().HasForeignKey(j => j.DriverId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(j => j.Payout).WithMany(p => p.Jobs).HasForeignKey(j => j.PayoutId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(j => j.Items).WithOne(i => i.DeliveryJob).HasForeignKey(i => i.DeliveryJobId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<PaymentTransaction>(e =>
        {
            e.HasIndex(t => t.TranId).IsUnique();
            e.HasIndex(t => new { t.Status, t.Provider });
            e.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(t => t.Method).HasConversion<string>().HasMaxLength(20);
        });

        builder.Entity<PushDevice>(e =>
        {
            e.HasIndex(d => d.EndpointHash).IsUnique();
            e.HasIndex(d => d.UserId);
            e.HasOne(d => d.User).WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<WishlistItem>(e =>
        {
            e.HasIndex(w => new { w.UserId, w.ProductId }).IsUnique();
            e.HasOne(w => w.User).WithMany().HasForeignKey(w => w.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(w => w.Product).WithMany().HasForeignKey(w => w.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReturnRequest>(e =>
        {
            e.HasIndex(r => r.ReturnNumber).IsUnique();
            e.HasIndex(r => new { r.SellerId, r.Status });
            e.HasIndex(r => new { r.BuyerId, r.CreatedAtUtc });
            e.HasIndex(r => r.Status);
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Reason).HasConversion<string>().HasMaxLength(20);
            e.HasOne(r => r.OrderItem).WithMany(i => i.Returns).HasForeignKey(r => r.OrderItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(r => r.Buyer).WithMany().HasForeignKey(r => r.BuyerId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(r => r.Seller).WithMany().HasForeignKey(r => r.SellerId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<Payment>(e =>
        {
            e.Property(p => p.PaymentMethod).HasConversion<string>().HasMaxLength(20);
            e.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        });

        builder.Entity<ProductQuestion>(e =>
        {
            e.HasOne(q => q.Product).WithMany().HasForeignKey(q => q.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(q => q.Asker).WithMany().HasForeignKey(q => q.AskerId).OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(q => new { q.ProductId, q.AnsweredAtUtc });
            e.HasIndex(q => new { q.AskerId, q.CreatedAtUtc });
        });

        builder.Entity<StoreFollow>(e =>
        {
            e.HasOne(f => f.Buyer).WithMany().HasForeignKey(f => f.BuyerId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(f => f.Seller).WithMany().HasForeignKey(f => f.SellerId).OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(f => new { f.BuyerId, f.SellerId }).IsUnique();
            e.HasIndex(f => f.SellerId);
        });
    }
}
