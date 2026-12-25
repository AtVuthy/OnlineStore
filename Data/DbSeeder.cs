using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Models;

namespace OnlineStore.Data;

public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider services, IConfiguration config, ILogger logger)
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        await db.Database.MigrateAsync();

        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in new[] { Roles.Admin, Roles.Seller, Roles.Buyer, Roles.Driver })
            if (!await roles.RoleExistsAsync(role)) await roles.CreateAsync(new IdentityRole(role));

        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var s = config.GetSection("Seed");
        var development = services.GetRequiredService<IHostEnvironment>().IsDevelopment();
        var adminEmail = s["AdminEmail"] ?? "admin@onlinestore.local";
        // On a live server the first administrator needs a password of your own: the developer default is never used there.
        if (await users.FindByEmailAsync(adminEmail) is null && SeedPolicy.AdminProblem(development, s) is { } adminProblem)
            throw new InvalidOperationException(adminProblem);
        await EnsureUserAsync(users, logger, adminEmail, s["AdminPassword"] ?? "Admin@12345",
            "Store Administrator", Roles.Admin);

        if (!await db.Categories.AnyAsync())
        {
            db.Categories.AddRange(
                new Category { CategoryName = "Electronics", Icon = "phone", Description = "Phones, laptops, audio and accessories" },
                new Category { CategoryName = "Fashion", Icon = "bag", Description = "Clothing, shoes and bags" },
                new Category { CategoryName = "Home & Kitchen", Icon = "house", Description = "Cookware, decor and appliances" },
                new Category { CategoryName = "Groceries", Icon = "basket", Description = "Food, drinks and daily essentials" },
                new Category { CategoryName = "Books", Icon = "book", Description = "Books and stationery" },
                new Category { CategoryName = "Beauty", Icon = "stars", Description = "Skin care and personal care" });
            await db.SaveChangesAsync();
        }

        // Common delivery companies in Cambodia (edit them under Admin → Delivery companies; add tracking pages there).
        if (!await db.Couriers.AnyAsync())
        {
            db.Couriers.AddRange(
                new Courier { Name = "J&T Express", SortOrder = 1 },
                new Courier { Name = "Vireak Buntham Express", SortOrder = 2 },
                new Courier { Name = "CE Express", SortOrder = 3 },
                new Courier { Name = "Grab Express", SortOrder = 4 },
                new Courier { Name = "Nham24", SortOrder = 5 },
                new Courier { Name = "Own delivery (our driver)", IsOwnDelivery = true, SortOrder = 6 });
            await db.SaveChangesAsync();
        }

        // Marketplace delivery fees per province (Phnom Penh $1.50, other provinces $3.00), editable under Admin → Delivery fees.
        await services.GetRequiredService<OnlineStore.Services.IDeliveryService>().MarketplaceAsync();

        // Demo sellers, buyer, products and orders: on by default for development,
        // switch off on a live server with "Seed": { "SampleData": false }.
        if (!SeedPolicy.SampleData(development, s))
        {
            logger.LogInformation("Sample data seeding is disabled (Seed:SampleData = false, the default on a live server).");
            return;
        }
        if (await users.FindByEmailAsync(s["BuyerEmail"] ?? "buyer@onlinestore.local") is null && SeedPolicy.SampleProblem(development, s) is { } sampleProblem)
            throw new InvalidOperationException(sampleProblem);

        var techHub = await EnsureUserAsync(users, logger, s["SellerEmail"] ?? "seller@onlinestore.local", s["SellerPassword"] ?? "Seller@12345",
            "Sokha Chan", Roles.Seller, "TechHub Phnom Penh", "Phones, laptops and accessories with local warranty.", SellerStatus.Approved);
        var green = await EnsureUserAsync(users, logger, "greenmarket@onlinestore.local", s["SellerPassword"] ?? "Seller@12345",
            "Dara Kim", Roles.Seller, "Green Market", "Local groceries, coffee and home goods.", SellerStatus.Approved);
        await EnsureUserAsync(users, logger, "newseller@onlinestore.local", s["SellerPassword"] ?? "Seller@12345",
            "Vanna Meas", Roles.Seller, "Vanna Fashion", "Handmade bags and clothing.", SellerStatus.Pending);
        var buyer = await EnsureUserAsync(users, logger, s["BuyerEmail"] ?? "buyer@onlinestore.local", s["BuyerPassword"] ?? "Buyer@12345",
            "Demo Buyer", Roles.Buyer);
        if (buyer is not null && buyer.Address is null)
        {
            buyer.Address = "No. 12, Street 271, Phnom Penh";
            buyer.PhoneNumber = "012 345 678";
            buyer.Province = Provinces.PhnomPenh;
            await users.UpdateAsync(buyer);
        }

        // Pickup addresses for drivers, and an approved demo driver (motorcycle, Phnom Penh + Kandal).
        if (techHub is not null && techHub.Address is null) { techHub.Address = "No. 45, Monivong Blvd, Phnom Penh"; techHub.PhoneNumber ??= "011 222 333"; await users.UpdateAsync(techHub); }
        // TechHub has a map pin (drivers get directions); Green Market has none, to show both cases.
        if (techHub is not null && techHub.StoreLatitude is null) { techHub.StoreLatitude = 11.564900m; techHub.StoreLongitude = 104.921000m; await users.UpdateAsync(techHub); }
        // A staff member who only handles support (Admin → Team & access).
        await EnsureUserAsync(users, logger, "support@onlinestore.local", s["StaffPassword"] ?? "Staff@12345", "Sreyneang Support", Roles.Admin, staffAreas: StaffArea.Support);
        if (green is not null && green.Address is null) { green.Address = "No. 8, Street 63, BKK1, Phnom Penh"; green.PhoneNumber ??= "017 444 555"; await users.UpdateAsync(green); }
        var driver = await EnsureUserAsync(users, logger, "driver@onlinestore.local", s["DriverPassword"] ?? "Driver@12345", "Rith Sok", Roles.Driver);
        if (driver is not null && driver.DriverStatus == DriverStatus.None)
        {
            driver.DriverStatus = DriverStatus.Approved; driver.DriverOnline = true; driver.VehicleType = VehicleType.Motorcycle;
            driver.VehiclePlate = "1AB-2345"; driver.DriverProvinces = "Phnom Penh;Kandal"; driver.PhoneNumber = "096 123 4567";
            await users.UpdateAsync(driver);
        }

        // Demo sellers' delivery companies (the default is preselected when they ship).
        if (techHub is not null && green is not null && !await db.SellerCouriers.AnyAsync())
        {
            var byName = await db.Couriers.ToDictionaryAsync(c => c.Name, c => c.CourierId);
            db.SellerCouriers.AddRange(
                new SellerCourier { SellerId = techHub.Id, CourierId = byName["J&T Express"], IsDefault = true },
                new SellerCourier { SellerId = techHub.Id, CourierId = byName["Vireak Buntham Express"] },
                new SellerCourier { SellerId = green.Id, CourierId = byName["Grab Express"], IsDefault = true },
                new SellerCourier { SellerId = green.Id, CourierId = byName["Own delivery (our driver)"] });
            await db.SaveChangesAsync();
        }

        // Green Market sets its own delivery fees; TechHub uses the marketplace prices.
        if (green is not null && !await db.DeliveryProfiles.AnyAsync(p => p.SellerId == green.Id))
        {
            db.DeliveryProfiles.Add(new DeliveryProfile
            {
                SellerId = green.Id, DefaultFee = 2.50m, FreeOver = 20m,
                Rates =
                [
                    new DeliveryRate { Province = Provinces.PhnomPenh, Fee = 1.00m },
                    new DeliveryRate { Province = "Kandal", Fee = 1.50m },
                    new DeliveryRate { Province = "Ratanakiri", NoDelivery = true }
                ]
            });
            await db.SaveChangesAsync();
        }

        if (techHub is not null && green is not null && !await db.Products.AnyAsync())
        {
            var cat = await db.Categories.ToDictionaryAsync(c => c.CategoryName, c => c.CategoryId);
            db.Products.AddRange(
                P("Wireless Earbuds Pro", "Bluetooth 5.3, noise cancelling, 30 h battery with case.", 39.90m, 25, cat["Electronics"], techHub.Id),
                P("USB-C Fast Charger 65W", "Charges laptops, tablets and phones. GaN, foldable plug.", 24.50m, 40, cat["Electronics"], techHub.Id),
                P("Smartwatch Fit 2", "Heart rate, sleep tracking, 10-day battery, water resistant.", 59.00m, 12, cat["Electronics"], techHub.Id),
                P("Mechanical Keyboard", "Hot-swappable switches, RGB backlight, USB-C.", 49.99m, 3, cat["Electronics"], techHub.Id),
                P("Laptop Backpack", "Fits 15.6\" laptops, water resistant, USB charging port.", 29.00m, 18, cat["Fashion"], techHub.Id),
                P("Phone Case Clear", "Shockproof clear case for most popular models.", 6.50m, 0, cat["Electronics"], techHub.Id),
                P("Kampot Pepper 100g", "Black Kampot pepper, protected geographical indication.", 8.50m, 60, cat["Groceries"], green.Id),
                P("Mondulkiri Coffee 500g", "Medium roast whole beans from Mondulkiri farms.", 12.00m, 35, cat["Groceries"], green.Id),
                P("Palm Sugar 1kg", "Natural palm sugar from Kampong Speu.", 4.75m, 80, cat["Groceries"], green.Id),
                P("Rattan Storage Basket", "Handwoven rattan basket with lid, 30 cm.", 18.00m, 10, cat["Home & Kitchen"], green.Id),
                P("Clay Cooking Pot", "Traditional clay pot for soups and rice, 2 L.", 11.00m, 7, cat["Home & Kitchen"], green.Id),
                P("Coconut Oil Soap Set", "Set of 4 natural soaps made with virgin coconut oil.", 9.90m, 4, cat["Beauty"], green.Id));
            await db.SaveChangesAsync();
            // One product on sale for a week, so the Deals row and sale prices can be seen.
            var backpack = await db.Products.FirstAsync(x => x.ProductName == "Laptop Backpack");
            backpack.SalePrice = 22.90m;
            backpack.SaleEndsAtUtc = DateTime.UtcNow.Date.AddDays(8);
            await db.SaveChangesAsync();
            logger.LogInformation("Seeded sample products.");
        }

        // A product with options (size × colour), so the option picker can be tried.
        if (green is not null && !await db.Products.AnyAsync(p => p.ProductName == "Cotton T-shirt"))
        {
            var fashion = await db.Categories.Where(c => c.CategoryName == "Fashion").Select(c => c.CategoryId).FirstAsync();
            var shirt = P("Cotton T-shirt", "Soft 100% cotton T-shirt made in Cambodia. Choose your size and colour.", 7.50m, 0, fashion, green.Id);
            shirt.VariantLabel = "Size / Colour";
            var stock = new Dictionary<string, int> { ["S"] = 6, ["M"] = 10, ["L"] = 8, ["XL"] = 0 };
            var k = 0;
            foreach (var size in stock.Keys)
                foreach (var colour in new[] { "Black", "White" })
                    shirt.Variants.Add(new ProductVariant { Name = $"{size} / {colour}", Stock = stock[size], Price = size == "XL" ? 8.50m : null, SortOrder = k++ });
            shirt.Variants.First(v => v.Name == "XL / White").Stock = 3;
            shirt.Stock = shirt.Variants.Sum(v => v.Stock);
            db.Products.Add(shirt);
            await db.SaveChangesAsync();
        }

        if (buyer is not null && !await db.Orders.AnyAsync())
        {
            var earbuds = await db.Products.FirstAsync(p => p.ProductName == "Wireless Earbuds Pro");
            var coffee = await db.Products.FirstAsync(p => p.ProductName == "Mondulkiri Coffee 500g");
            var pepper = await db.Products.FirstAsync(p => p.ProductName == "Kampot Pepper 100g");
            db.Orders.Add(new Order
            {
                OrderNumber = "OS-DEMO-000001", BuyerId = buyer.Id, Status = OrderStatus.Delivered,
                CreatedAtUtc = DateTime.UtcNow.AddDays(-12),
                RecipientName = buyer.FullName, Phone = "012 345 678", ShippingAddress = buyer.Address ?? "Phnom Penh",
                Subtotal = 51.90m, DeliveryFee = 0, TotalAmount = 51.90m,
                Items =
                [
                    Line(earbuds, 1, FulfilmentStatus.Delivered),
                    Line(coffee, 1, FulfilmentStatus.Delivered)
                ],
                Payment = new Payment { PaymentMethod = PaymentMethod.CashOnDelivery, Status = PaymentStatus.Paid, Amount = 51.90m, PaidAtUtc = DateTime.UtcNow.AddDays(-9), ConfirmedBy = "Collected on delivery" }
            });
            db.Orders.Add(new Order
            {
                OrderNumber = "OS-DEMO-000002", BuyerId = buyer.Id, Status = OrderStatus.Pending,
                RecipientName = buyer.FullName, Phone = "012 345 678", ShippingAddress = buyer.Address ?? "Phnom Penh", Province = Provinces.PhnomPenh,
                Subtotal = 17.00m, DeliveryFee = 1.50m, TotalAmount = 18.50m,
                Items = [Line(pepper, 2, FulfilmentStatus.Pending, delivery: 1.50m)],
                Payment = new Payment { PaymentMethod = PaymentMethod.BankTransfer, Status = PaymentStatus.Pending, Amount = 18.50m, ProviderReference = "ABA-778812" }
            });
            pepper.Stock -= 2;
            await db.SaveChangesAsync();
        }

        // Demo coupons: one from the marketplace, one from Green Market.
        if (green is not null && !await db.Coupons.AnyAsync())
        {
            db.Coupons.AddRange(
                new Coupon { Code = "WELCOME10", Description = "10% off first orders over $20 (max $5)", Type = CouponType.Percent, Value = 10, MinSubtotal = 20, MaxDiscount = 5, PerBuyerLimit = 1 },
                new Coupon { Code = "GREEN2", SellerId = green.Id, Description = "$2 off Green Market orders over $10", Type = CouponType.Fixed, Value = 2, MinSubtotal = 10, PerBuyerLimit = 3 });
            await db.SaveChangesAsync();
        }

        // A verified review on the delivered demo order.
        if (buyer is not null && !await db.Reviews.AnyAsync())
        {
            var earbuds = await db.Products.FirstOrDefaultAsync(p => p.ProductName == "Wireless Earbuds Pro");
            if (earbuds is not null && await db.OrderItems.AnyAsync(i => i.ProductId == earbuds.ProductId && i.FulfilmentStatus == FulfilmentStatus.Delivered))
            {
                db.Reviews.Add(new Review { ProductId = earbuds.ProductId, BuyerId = buyer.Id, Rating = 5, Comment = "Great sound and the battery really lasts. Delivered in two days.",
                    SellerReply = "Thank you! Enjoy your earbuds.", RepliedAtUtc = DateTime.UtcNow.AddDays(-2), CreatedAtUtc = DateTime.UtcNow.AddDays(-3), UpdatedAtUtc = DateTime.UtcNow.AddDays(-3) });
                earbuds.RatingAverage = 5; earbuds.RatingCount = 1;
                await db.SaveChangesAsync();
            }
        }
    }

    private static Product P(string name, string desc, decimal price, int stock, int categoryId, string sellerId) => new()
    {
        ProductName = name, Description = desc, Price = price, Stock = stock, CategoryId = categoryId, SellerId = sellerId
    };

    private static OrderItem Line(Product p, int qty, FulfilmentStatus status, decimal delivery = 0)
    {
        var line = new OrderItem
        {
            ProductId = p.ProductId, ProductName = p.ProductName, SellerId = p.SellerId, Quantity = qty, UnitPrice = p.Price,
            FulfilmentStatus = status,
            // Delivered long enough ago to be payable, so the payout flow can be tried at once.
            ShippedAtUtc = status == FulfilmentStatus.Delivered ? DateTime.UtcNow.AddDays(-10) : null,
            DeliveredAtUtc = status == FulfilmentStatus.Delivered ? DateTime.UtcNow.AddDays(-9) : null
        };
        line.ApplyMoney(0, 0, 10m);
        line.SetDeliveryShare(delivery);
        return line;
    }

    private static async Task<ApplicationUser?> EnsureUserAsync(UserManager<ApplicationUser> users, ILogger logger, string email,
        string password, string fullName, string role, string? storeName = null, string? storeDescription = null,
        SellerStatus sellerStatus = SellerStatus.None, StaffArea? staffAreas = null)
    {
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email, Email = email, EmailConfirmed = true, FullName = fullName,
                StoreName = storeName, StoreDescription = storeDescription, SellerStatus = sellerStatus,
                StaffAreas = staffAreas   // only when the account is first made; later changes are kept
            };
            var result = await users.CreateAsync(user, password);
            if (!result.Succeeded)
            {
                logger.LogError("Could not seed {Email}: {Errors}", email, string.Join("; ", result.Errors.Select(e => e.Description)));
                return null;
            }
        }
        if (!await users.IsInRoleAsync(user, role)) await users.AddToRoleAsync(user, role);
        return user;
    }
}
