using ERP.Context;
using ERP.Models;
using Microsoft.EntityFrameworkCore;

namespace ERP.Tests;

// Test assembly only. These records are illustrative, not completed workflow evidence.
internal static class SyntheticFixtures
{
    public const string Prefix = "SYNTHETIC ONLY";
    public static readonly DateTime WallTime = new(2026, 12, 17, 12, 30, 0, DateTimeKind.Unspecified);
    public static Site Site(string suffix = "Site") => new() { Name = $"{Prefix} {suffix}", Location = $"{Prefix} Location", PettyCashLimit = 1000 };
    public static UserRole Role() => new() { Role = $"{Prefix} Viewer", CanGetStockReport = true };
    public static Employee Employee(Site site, UserRole role) => new()
    {
        FName = Prefix,
        MName = "Fixture",
        LName = "Employee",
        Position = $"{Prefix} Tester",
        Status = 1,
        EmployeeSite = site,
        UserRole = role
    };
    public static Item Material() => new()
    {
        Name = $"{Prefix} Material",
        Type = ITEMTYPE.MATERIAL,
        Material = new Material { Unit = "each", Spec = $"{Prefix} Specification", Cost = 1.25m, IsTransferable = true }
    };
    public static EquipmentCategory Category() => new() { Name = $"{Prefix} Category" };
    public static Item Equipment(EquipmentCategory category) => new()
    {
        Name = $"{Prefix} Equipment",
        Type = ITEMTYPE.EQUIPMENT,
        Equipment = new Equipment { EquipmentCategory = category, Unit = "each", Description = $"{Prefix} Equipment description" }
    };
    public static EquipmentModel Model(Item equipment) => new() { Name = $"{Prefix} Model", Equipment = equipment.Equipment, Cost = 25m };
    public static MaterialSiteQty MaterialStock(Item material, Site site) => new() { Item = material, Site = site, Qty = 10, MinimumQty = 2 };
    public static EquipmentSiteQty EquipmentStock(EquipmentModel model, Site site) => new() { EquipmentModel = model, Site = site, Qty = 1, MinimumQty = 2 };
    public static EquipmentAsset Asset(EquipmentModel model, Site site) => new()
    {
        EquipmentModel = model,
        CurrentSite = site,
        AssetNo = $"{Prefix}-ASSET-001",
        SerialNo = $"{Prefix}-SERIAL-001"
    };
    public static Notification Notification(Site site, Employee employee) => new()
    {
        Site = site,
        Employee = employee,
        Title = $"{Prefix} Notification",
        Content = $"{Prefix} Fixture message",
        Type = "Stock",
        Date = WallTime
    };
    public static Purchase Purchase(Site site, Employee employee, Item material) => new()
    {
        ReceivingSite = site,
        RequestedBy = employee,
        RequestDate = WallTime,
        PurchaseItems = [new PurchaseItem { Item = material, QtyRequested = 1, RequestRemark = Prefix }]
    };
    public static BulkPurchase BulkPurchase(Employee employee, Item material) => new()
    {
        RequestedBy = employee,
        RequestDate = WallTime,
        BulkPurchaseItems = [new BulkPurchaseItem { Item = material, QtyRequested = 1, RequestRemark = Prefix }]
    };
    public static Buy Buy(Site site, Employee employee, Item material) => new()
    {
        BuySite = site,
        RequestedBy = employee,
        RequestDate = WallTime,
        BuyItems = [new BuyItem { Item = material, QtyRequested = 1, RequestRemark = Prefix }]
    };
    public static Receive Receive(Site site, Employee employee, Purchase purchase, Item material) => new()
    {
        ReceivingSite = site,
        ReceivedBy = employee,
        Purchase = purchase,
        ReceiveDate = WallTime,
        ReceiveItems = [new ReceiveItem { Item = material, QtyReceived = 1, ReceiveRemark = Prefix }]
    };
    public static Issue Issue(Site site, Employee employee, Item material) => new()
    {
        Site = site,
        RequestedBy = employee,
        RequestDate = WallTime,
        IssueItems = [new IssueItem { Item = material, QtyRequested = 1, RequestRemark = Prefix }]
    };
    public static Borrow Borrow(Site site, Employee employee, Item equipment, EquipmentModel model) => new()
    {
        Site = site,
        RequestedBy = employee,
        RequestDate = WallTime,
        BorrowItems = [new BorrowItem { Item = equipment, EquipmentModelId = model.EquipmentModelId, QtyRequested = 1, RequestRemark = Prefix }]
    };
    public static Return Return(Site site, Employee employee) => new() { Site = site, ReturnedBy = employee, ReturnDate = WallTime };
    public static Transfer Transfer(Site from, Site to, Employee employee, Item material) => new()
    {
        SendSite = from,
        ReceiveSite = to,
        RequestedBy = employee,
        RequestDate = WallTime,
        DeliveredBy = Prefix,
        TransferItems = [new TransferItem { Item = material, QtyRequested = 1, RequestRemark = Prefix }]
    };
    public static Maintenance Maintenance(Site site, Employee employee, Item equipment, EquipmentModel model, EquipmentAsset asset) => new()
    {
        Site = site,
        RequestedBy = employee,
        Item = equipment,
        EquipmentModel = model,
        EquipmentAsset = asset,
        RequestDate = WallTime,
        Reason = $"{Prefix} Inspection"
    };

    public static async Task Seed(DataContext db)
    {
        var site = Site();
        var otherSite = Site("Destination");
        var employee = Employee(site, Role());
        var material = Material();
        var equipment = Equipment(Category());
        var model = Model(equipment);
        var asset = Asset(model, site);
        db.AddRange(site, otherSite, employee, material, equipment, model, asset,
            MaterialStock(material, site), EquipmentStock(model, site), Notification(site, employee));
        await db.SaveChangesAsync(); // Existing scalar model IDs in transaction lines need generated principals.
        var purchase = Purchase(site, employee, material);
        db.AddRange(purchase, BulkPurchase(employee, material), Buy(site, employee, material),
            Receive(site, employee, purchase, material), Issue(site, employee, material),
            Borrow(site, employee, equipment, model), Return(site, employee),
            Transfer(site, otherSite, employee, material), Maintenance(site, employee, equipment, model, asset));
        await db.SaveChangesAsync();
    }

    public static async Task Verify(DataContext db)
    {
        Assert.Equal(2, await db.Sites.CountAsync());
        Assert.Equal(2, await db.Items.CountAsync());
        Assert.Single(await db.Materials.ToListAsync());
        Assert.Single(await db.Equipments.ToListAsync());
        Assert.Single(await db.EquipmentCategories.ToListAsync());
        Assert.Single(await db.EquipmentModels.ToListAsync());
        Assert.Equal(10, (await db.MaterialSiteQties.SingleAsync()).Qty);
        Assert.Equal(1, (await db.EquipmentSiteQties.SingleAsync()).Qty);
        Assert.StartsWith(Prefix, (await db.EquipmentAssets.SingleAsync()).AssetNo);
        Assert.StartsWith(Prefix, (await db.Notifications.SingleAsync()).Title);
        Assert.Single(await db.Purchases.ToListAsync());
        Assert.Single(await db.BulkPurchases.ToListAsync());
        Assert.Single(await db.Buys.ToListAsync());
        Assert.Single(await db.Receives.ToListAsync());
        Assert.Single(await db.Issues.ToListAsync());
        Assert.Single(await db.Borrows.ToListAsync());
        Assert.Single(await db.Returns.ToListAsync());
        Assert.Single(await db.Transfers.ToListAsync());
        Assert.Single(await db.Maintenances.ToListAsync());
        Assert.Single(await db.PurchaseItems.ToListAsync());
        Assert.Single(await db.BulkPurchaseItems.ToListAsync());
        Assert.Single(await db.BuyItems.ToListAsync());
        Assert.Single(await db.ReceiveItems.ToListAsync());
        Assert.Single(await db.IssueItems.ToListAsync());
        Assert.Single(await db.BorrowItems.ToListAsync());
        Assert.Single(await db.TransferItems.ToListAsync());
        Assert.Equal(WallTime, (await db.Purchases.SingleAsync()).RequestDate);
    }
}
