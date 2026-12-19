using ERP.Models;
using ERP.Services.NotificationServices;
using ERP.Services.User;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ERP.Tests
{
    public class NotificationContentTests
    {
        [Theory]
        [InlineData(NOTIFICATIONTYPE.TRANSFER, TRANSFERSTATUS.REQUESTED, "Approve Transfer Request", "New Transfer Request With Transfer No: 42")]
        [InlineData(NOTIFICATIONTYPE.ISSUE, ISSUESTATUS.REQUESTED, "Approve Issue", "New Issue Request With Issue No: 42")]
        [InlineData(NOTIFICATIONTYPE.PURCHASE, PURCHASESTATUS.REQUESTED, "Check Purchase Request", "New Purchase Request With Request No: 42")]
        [InlineData(NOTIFICATIONTYPE.BULKPURCHASE, BULKPURCHASESTATUS.REQUESTED, "Approve Bulk Purchase Request", "Approve Bulk Purchase Request With Request No: 42")]
        [InlineData(NOTIFICATIONTYPE.BUY, BUYSTATUS.REQUESTED, "Check Buy Request", "New Buy Request With Request No: 42")]
        [InlineData(NOTIFICATIONTYPE.RECEIVE, RECEIVESTATUS.PURCHASED, "Receive Purchased Items", "New Receive Order With Request No: 42")]
        [InlineData(NOTIFICATIONTYPE.BORROW, BORROWSTATUS.REQUESTED, "Approve Borrow Request", "New Borrow Request With Borrow No: 42")]
        [InlineData(NOTIFICATIONTYPE.MAINTENANCE, MAINTENANCESTATUS.REQUESTED, "Approve Maintenance Request", "New Maintainance Request With Request No: 42")]
        [InlineData(NOTIFICATIONTYPE.RETURN, 0, "Borrowed Items Returned", "Borrowed Equipments Are Returned With Return No: 42")]
        public async Task ReplacingAnActionNotificationPreservesContentAndRecipients(string type, int status, string title, string content)
        {
            using var context = TestContext.Create();
            var previous = new Notification { Type = type, ActionId = 42, SiteId = 7, EmployeeId = 9 };
            context.Notifications.Add(previous);
            await context.SaveChangesAsync();
            var service = new NotificationService(context, new UserService(context, new HttpContextAccessor()));

            Assert.True(await service.Add(type, status, 42, 7, 9));
            context.ChangeTracker.Clear();

            var notifications = await context.Notifications.ToListAsync();
            Assert.Equal(2, notifications.Count);
            Assert.True(notifications.Single(row => row.NotificationId == previous.NotificationId).IsCleared);
            var current = Assert.Single(notifications, row => !row.IsCleared);
            Assert.Equal(title, current.Title);
            Assert.Equal(content, current.Content);
            Assert.Equal(type, current.Type);
            Assert.Equal(status, current.Status);
            Assert.Equal(42, current.ActionId);
            Assert.Equal(7, current.SiteId);
            Assert.Equal(9, current.EmployeeId);
        }
    }
}
