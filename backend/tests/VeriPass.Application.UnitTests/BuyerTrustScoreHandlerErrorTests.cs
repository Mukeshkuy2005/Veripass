using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VeriPass.Application.Common.Interfaces;
using VeriPass.Application.TrustScore;

namespace VeriPass.Application.UnitTests;

public class BuyerTrustScoreHandlerErrorTests
{
    [Fact]
    public async Task GetBuyerTrustScoreQueryHandler_ShouldNotLeakInternalExceptionMessage()
    {
        var trustScoreService = new Mock<IBuyerTrustScoreService>();
        trustScoreService
            .Setup(s => s.GetLatestScoreAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Npgsql relation \"trust_scores\" failure Host=10.0.0.5"));

        var handler = new GetBuyerTrustScoreQueryHandler(
            trustScoreService.Object,
            NullLogger<GetBuyerTrustScoreQueryHandler>.Instance);

        var result = await handler.Handle(
            new GetBuyerTrustScoreQuery(Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Unable to retrieve trust score at this time.");
        result.Error.Should().NotContain("Npgsql");
        result.Error.Should().NotContain("Host=10.0.0.5");
    }

    [Fact]
    public async Task GetBuyerTrustScoreQueryHandler_KeyNotFound_ReturnsFriendlyNotFoundMessage()
    {
        var trustScoreService = new Mock<IBuyerTrustScoreService>();
        trustScoreService
            .Setup(s => s.GetLatestScoreAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new KeyNotFoundException("No score row"));

        var handler = new GetBuyerTrustScoreQueryHandler(trustScoreService.Object);

        var result = await handler.Handle(
            new GetBuyerTrustScoreQuery(Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Trust score record was not found for this supplier.");
    }
}
