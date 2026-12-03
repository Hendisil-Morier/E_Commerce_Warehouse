using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.Shipping;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Domain.Entities.Review;

namespace ECommerceWarehouse.UnitTests.Services;

public class NewMarketplaceFeaturesTests
{
    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public IGenericRepository<T> Repository<T>() where T : class => throw new NotImplementedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
            => operation(cancellationToken);
        public void Dispose() { }
    }

    private sealed class InMemoryShippingRateRepo : IShippingRateRepository
    {
        public List<ShippingRate> Rates { get; } =
        [
            new() { ShippingRateId = 1, ZoneType = "IntraProvince", ZoneName = "Nội tỉnh", BaseFee = 15000m, BaseWeightGrams = 1000, ExtraFeePerKg = 4000m, FreeShipThreshold = 500000m, EstimatedDaysMin = 1, EstimatedDaysMax = 2, IsActive = true },
            new() { ShippingRateId = 2, ZoneType = "IntraRegion", ZoneName = "Nội miền", BaseFee = 25000m, BaseWeightGrams = 1000, ExtraFeePerKg = 6000m, FreeShipThreshold = 800000m, EstimatedDaysMin = 2, EstimatedDaysMax = 3, IsActive = true },
            new() { ShippingRateId = 3, ZoneType = "InterRegion", ZoneName = "Liên miền", BaseFee = 35000m, BaseWeightGrams = 1000, ExtraFeePerKg = 8000m, FreeShipThreshold = 1200000m, EstimatedDaysMin = 3, EstimatedDaysMax = 5, IsActive = true },
        ];

        public Task<List<ShippingRate>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Rates);

        public Task<ShippingRate?> GetByIdForUpdateAsync(int shippingRateId, CancellationToken cancellationToken = default)
            => Task.FromResult(Rates.FirstOrDefault(r => r.ShippingRateId == shippingRateId));
    }

    [Fact]
    public void VietnamGeoHelper_ResolvesZonesAndNearestWarehouseAccurately()
    {
        Assert.Equal("IntraProvince", VietnamGeoHelper.ResolveZoneType("Hà Nội", null, "TP. Hà Nội"));
        Assert.Equal("IntraRegion", VietnamGeoHelper.ResolveZoneType("Hà Nội", null, "Hải Phòng"));
        Assert.Equal("InterRegion", VietnamGeoHelper.ResolveZoneType("Hà Nội", null, "TP. Hồ Chí Minh"));

        var distFromHnToBinhDuong = VietnamGeoHelper.EstimateDistanceKm(null, null, "Hà Nội", null, "Bình Dương");
        var distFromHcmToBinhDuong = VietnamGeoHelper.EstimateDistanceKm(null, null, "TP. Hồ Chí Minh", null, "Bình Dương");
        Assert.True(distFromHcmToBinhDuong < distFromHnToBinhDuong);
        Assert.True(distFromHcmToBinhDuong < 50);
    }

    [Fact]
    public async Task ShippingRateService_CalculatesWeightOverageAndFreeShipThreshold()
    {
        var service = new ShippingRateService(
            new InMemoryShippingRateRepo(),
            new StubUnitOfWork(),
            new UpdateShippingRateRequestValidator());

        // Nội tỉnh, 2500g -> vượt 1500g -> làm tròn lên 2kg thêm -> 15000 + 2*4000 = 23000đ
        var quote1 = await service.CalculateQuoteAsync(
            1, "Shop A", 1, "Kho HN", "Hà Nội", null, null, null, "Hà Nội", 2500, 200000m);
        Assert.Equal("IntraProvince", quote1.ZoneType);
        Assert.False(quote1.IsFreeShip);
        Assert.Equal(23000m, quote1.ShippingFee);

        // Đạt ngưỡng miễn phí 500,000đ -> 0đ
        var quote2 = await service.CalculateQuoteAsync(
            1, "Shop A", 1, "Kho HN", "Hà Nội", null, null, null, "Hà Nội", 2500, 500000m);
        Assert.True(quote2.IsFreeShip);
        Assert.Equal(0m, quote2.ShippingFee);
    }

    [Fact]
    public void VnPayCryptoHelper_BuildsAndVerifiesHmacSha512_AndRejectsTamperedParams()
    {
        const string secret = "TEST_VNPAY_SECRET_KEY_1234567890";
        var rawParams = new Dictionary<string, string>
        {
            ["vnp_Version"] = "2.1.0",
            ["vnp_Command"] = "pay",
            ["vnp_TmnCode"] = "DEMO1234",
            ["vnp_Amount"] = "15000000",
            ["vnp_TxnRef"] = "ORD-20261130-001",
            ["vnp_ResponseCode"] = "00"
        };

        var signedQuery = VnPayCryptoHelper.BuildSignedQuery(rawParams, secret);
        var parsed = signedQuery.Split('&')
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => System.Net.WebUtility.UrlDecode(p[1]));

        Assert.True(VnPayCryptoHelper.VerifySignature(parsed, secret));

        // Giả mạo số tiền -> chữ ký phải bị từ chối
        var tampered = new Dictionary<string, string>(parsed) { ["vnp_Amount"] = "100" };
        Assert.False(VnPayCryptoHelper.VerifySignature(tampered, secret));

        // Thiếu chữ ký -> bị từ chối
        var missingHash = new Dictionary<string, string>(parsed);
        missingHash.Remove("vnp_SecureHash");
        Assert.False(VnPayCryptoHelper.VerifySignature(missingHash, secret));
    }

    [Fact]
    public void SePayHelper_VerifiesApiKeyInConstantTime_AndRejectsInvalidHeaders()
    {
        const string expectedKey = "sepay_live_secret_987654321";

        Assert.True(SePayHelper.VerifyApiKey($"Apikey {expectedKey}", expectedKey));
        Assert.True(SePayHelper.VerifyApiKey($"apikey {expectedKey}  ", expectedKey));
        Assert.False(SePayHelper.VerifyApiKey($"Bearer {expectedKey}", expectedKey));
        Assert.False(SePayHelper.VerifyApiKey("Apikey wrong_key", expectedKey));
        Assert.False(SePayHelper.VerifyApiKey(null, expectedKey));
        Assert.False(SePayHelper.VerifyApiKey($"Apikey {expectedKey}", string.Empty));
    }

    [Fact]
    public void SePayHelper_ExtractsOrderTokenAndBuildsValidVietQrUrl()
    {
        var transferContent = SePayHelper.BuildTransferContent("ORD-20261130103000-A1B2C3");
        Assert.Equal("ORD20261130103000A1B2C3", transferContent);

        // Trích từ trường code của SePay
        Assert.Equal(
            "ORD20261130103000A1B2C3",
            SePayHelper.ExtractNormalizedOrderToken("ORD20261130103000A1B2C3", "Chuyen khoan"));

        // Trích từ nội dung ngân hàng có nhiều ký tự nhiễu xung quanh
        Assert.Equal(
            "ORD20261130103000A1B2C3",
            SePayHelper.ExtractNormalizedOrderToken(null, "MBVCB.556677.ORD20261130103000A1B2C3.CT tu 0123456789"));

        // Trích mã đơn có dấu gạch ngang
        Assert.Equal(
            "ORD20261130103000A1B2C3",
            SePayHelper.ExtractNormalizedOrderToken(null, "NGUYEN VAN A chuyen tien ORD-20261130103000-A1B2C3"));

        // Trích mã đơn tùy biến ngắn
        Assert.Equal(
            "ORDTEST01",
            SePayHelper.ExtractNormalizedOrderToken(null, "Thanh toan don ORD-TEST-01"));

        // Chuyển khoản cá nhân không chứa mã đơn -> trả về null
        Assert.Null(SePayHelper.ExtractNormalizedOrderToken(null, "Chuyen tien an trua"));

        var options = new SePayOptions
        {
            BankCode = "MB",
            AccountNumber = "0123456789",
            AccountName = "NGUYEN VAN A"
        };
        var qrUrl = SePayHelper.BuildQrImageUrl(options, 250000m, transferContent);
        Assert.Equal(
            "https://qr.sepay.vn/img?acc=0123456789&bank=MB&amount=250000&des=ORD20261130103000A1B2C3&template=compact",
            qrUrl);
    }
}
