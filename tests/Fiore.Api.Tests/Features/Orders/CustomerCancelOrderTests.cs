using System.Net;
using System.Net.Http.Json;
using Fiore.Api.Domain.Catalog;
using Fiore.Api.Domain.Commerce;
using Fiore.Api.Features.Common;
using Fiore.Api.Infrastructure.Persistence;
using Fiore.Api.Tests.Features.Catalog.ListProducts;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fiore.Api.Tests.Features.Orders;

/// <summary>EAN-525: customer cancels an order from the public tracking link.</summary>
public sealed class CustomerCancelOrderTests
{
    [Theory]
    [InlineData(OrderStatus.PendingPayment, PaymentStatus.Initiated, PaymentStatus.Failed)]
    [InlineData(OrderStatus.Paid, PaymentStatus.Succeeded, PaymentStatus.Succeeded)]
    [InlineData(OrderStatus.Accepted, PaymentStatus.Succeeded, PaymentStatus.Succeeded)]
    public async Task Cancels_order_before_assembly_and_returns_stock(OrderStatus status, PaymentStatus paymentStatus, PaymentStatus expectedPaymentStatus)
    {
        using var factory = new ListProductsWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedOrderAsync(factory, status, paymentStatus, orderedQuantity: 2, stockLeft: 3);

        var response = await client.PostAsJsonAsync($"/api/v1/orders/track/{seeded.TrackingCode}/cancel", new { reason = "Змінилися плани" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<CancelResponse>())!.Status.Should().Be("cancelled");

        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FioreDbContext>();
        var order = await dbContext.Orders.Include(o => o.Payment).Include(o => o.StatusHistory).SingleAsync(o => o.Id == seeded.OrderId);
        order.Status.Should().Be(OrderStatus.Cancelled);
        order.Payment!.Status.Should().Be(expectedPaymentStatus);
        order.StatusHistory.Should().Contain(h => h.Status == OrderStatus.Cancelled && h.Note.Contains("Змінилися плани"));
        var inventory = await dbContext.Set<ProductInventory>().SingleAsync(i => i.ProductId == seeded.ProductId);
        inventory.QuantityAvailable.Should().Be(5);
    }

    [Theory]
    [InlineData(OrderStatus.Assembling)]
    [InlineData(OrderStatus.OutForDelivery)]
    [InlineData(OrderStatus.Delivered)]
    [InlineData(OrderStatus.Cancelled)]
    public async Task Rejects_cancellation_once_assembly_has_started(OrderStatus status)
    {
        using var factory = new ListProductsWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedOrderAsync(factory, status, PaymentStatus.Succeeded, orderedQuantity: 2, stockLeft: 3);

        var response = await client.PostAsJsonAsync($"/api/v1/orders/track/{seeded.TrackingCode}/cancel", new { });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FioreDbContext>();
        (await dbContext.Orders.SingleAsync(o => o.Id == seeded.OrderId)).Status.Should().Be(status);
        (await dbContext.Set<ProductInventory>().SingleAsync(i => i.ProductId == seeded.ProductId)).QuantityAvailable.Should().Be(3);
    }

    [Fact]
    public async Task Unknown_tracking_code_returns_not_found()
    {
        using var factory = new ListProductsWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/orders/track/unknown-code/cancel", new { });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Too_long_reason_is_rejected()
    {
        using var factory = new ListProductsWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedOrderAsync(factory, OrderStatus.Paid, PaymentStatus.Succeeded, orderedQuantity: 1, stockLeft: 1);

        var response = await client.PostAsJsonAsync($"/api/v1/orders/track/{seeded.TrackingCode}/cancel", new { reason = new string('x', 201) });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static async Task<(Guid OrderId, Guid ProductId, string TrackingCode)> SeedOrderAsync(
        ListProductsWebApplicationFactory factory,
        OrderStatus status,
        PaymentStatus paymentStatus,
        int orderedQuantity,
        int stockLeft)
    {
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FioreDbContext>();
        var now = DateTimeOffset.UtcNow;
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var trackingCode = CommerceRules.NewTrackingCode();
        var scheduledFrom = new DateTimeOffset(now.Date.AddDays(1).AddHours(10), TimeSpan.Zero);

        var product = new Product
        {
            Id = productId,
            Sku = $"SKU-{productId:N}"[..16],
            Name = "Букет для тесту",
            BasePrice = 500m,
            CreatedAt = now,
            UpdatedAt = now,
            Inventory = new ProductInventory { ProductId = productId, QuantityAvailable = stockLeft, UpdatedAt = now }
        };
        dbContext.Products.Add(product);

        dbContext.Orders.Add(new Order
        {
            Id = orderId,
            SourceCartId = Guid.NewGuid(),
            TrackingCode = trackingCode,
            ContactName = "Замовник",
            ContactEmail = "buyer@example.test",
            ContactPhone = "+380500000000",
            Status = status,
            Currency = "UAH",
            SubtotalAmount = 500m * orderedQuantity,
            DeliveryFeeAmount = 120m,
            TotalAmount = 500m * orderedQuantity + 120m,
            CreatedAt = now,
            UpdatedAt = now,
            Items =
            [
                new OrderItem
                {
                    Id = Guid.NewGuid(),
                    OrderId = orderId,
                    ProductId = productId,
                    Product = product,
                    ProductName = product.Name,
                    ProductSku = product.Sku,
                    UnitPrice = 500m,
                    Quantity = orderedQuantity,
                    LineTotal = 500m * orderedQuantity
                }
            ],
            Delivery = new OrderDelivery
            {
                OrderId = orderId,
                RecipientName = "Іванна Петренко",
                RecipientPhone = "+380991112233",
                City = "Чернівці",
                Street = "Головна",
                Building = "12",
                ScheduledFrom = scheduledFrom,
                ScheduledTo = scheduledFrom.AddHours(2)
            },
            Payment = new Payment
            {
                Id = Guid.NewGuid(),
                OrderId = orderId,
                Provider = "sandbox",
                ProviderPaymentId = $"pay-{orderId:N}",
                Status = paymentStatus,
                Amount = 500m * orderedQuantity + 120m,
                Currency = "UAH",
                CreatedAt = now,
                UpdatedAt = now
            }
        });
        await dbContext.SaveChangesAsync();
        return (orderId, productId, trackingCode);
    }

    private sealed record CancelResponse(string Status);
}
