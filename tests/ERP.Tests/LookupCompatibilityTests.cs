using ERP.Models;
using ERP.Services.AssetNumberServices;
using ERP.Services.BulkPurchaseServices;
using ERP.Services.BuyServices;
using ERP.Services.ItemSiteQtyServices;
using ERP.Services.PurchaseServices;
using ERP.Services.ReceiveServices;
using ERP.Services.SiteServices;
using ERP.Services.User;
using Microsoft.AspNetCore.Http;

namespace ERP.Tests
{
    public class LookupCompatibilityTests
    {
        [Fact]
        public async Task LookupsPreserveRelatedRecordsAndMissingRecordErrors()
        {
            using var context = TestContext.Create();
            var site = new Site { Name = "Synthetic lookup site" };
            var employee = new Employee { FName = "Synthetic", UserRole = new UserRole { Role = "Synthetic role" } };
            var purchase = new Purchase { RequestedBy = employee, ReceivingSite = site };
            var buy = new Buy { RequestedBy = employee, BuySite = site };
            var bulk = new BulkPurchase { RequestedBy = employee };
            var receive = new Receive { ReceivedBy = employee, ReceivingSite = site, Purchase = purchase };
            context.AddRange(purchase, buy, bulk, receive);
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            var user = new UserService(context, new HttpContextAccessor());
            var notifications = new RecordingNotifications();
            var stock = new ItemSiteQtyService(context, notifications);
            var purchases = new PurchaseService(context, notifications, user, stock);
            var buys = new BuyService(context, notifications, user, stock);
            var bulks = new BulkPurchaseService(context, notifications, user);
            var receives = new ReceiveService(context, notifications, user, new AssetNumberService(context), stock);
            var sites = new SiteService(context);

            Assert.Equal(site.Name, (await sites.GetOne(site.SiteId)).Name);
            Assert.Equal(employee.FName, (await purchases.GetById(purchase.PurchaseId)).RequestedBy.FName);
            Assert.Equal(site.Name, (await buys.GetById(buy.BuyId)).BuySite.Name);
            Assert.Equal(employee.FName, (await bulks.GetById(bulk.BulkPurchaseId)).RequestedBy.FName);
            Assert.Equal(employee.FName, (await receives.GetById(receive.ReceiveId)).ReceivedBy.FName);
            Assert.Equal("Site Not Found.", (await Assert.ThrowsAsync<KeyNotFoundException>(() => sites.GetOne(int.MaxValue))).Message);
            Assert.Equal("Purchase Not Found.", (await Assert.ThrowsAsync<KeyNotFoundException>(() => purchases.GetById(int.MaxValue))).Message);
            Assert.Equal("Buy Not Found.", (await Assert.ThrowsAsync<KeyNotFoundException>(() => buys.GetById(int.MaxValue))).Message);
            Assert.Equal("BulkPurchase Not Found.", (await Assert.ThrowsAsync<KeyNotFoundException>(() => bulks.GetById(int.MaxValue))).Message);
            Assert.Equal("Receive Not Found.", (await Assert.ThrowsAsync<KeyNotFoundException>(() => receives.GetById(int.MaxValue))).Message);
            Assert.Empty(notifications.Added);
            Assert.Empty(notifications.Cleared);
        }
    }
}
