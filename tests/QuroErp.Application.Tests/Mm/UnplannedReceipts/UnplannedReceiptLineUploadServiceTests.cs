using FluentAssertions;
using QuroErp.Application.Common;
using QuroErp.Application.Mm.UnplannedReceipts;
using QuroErp.Contracts.Mm.UnplannedReceipts;

namespace QuroErp.Application.Tests.Mm.UnplannedReceipts;

/// <summary>
/// The line file size and line count check (MM-BR-209): a file error, 400 like the other uploads. The file is checked before
/// any repository is used, so the service needs none here.
/// </summary>
public class UnplannedReceiptLineUploadServiceTests
{
    private readonly UnplannedReceiptLineUploadService _service = new(null!, null!, null!, null!);

    [Fact, Trait("Id", "MM-UC-024-T03"), Trait("Rule", "MM-BR-209")]
    public async Task Read_OverOneMegabyteOrAThousandLines_IsBadRequestMmE209_WithMaxBytesAndLines()
    {
        var big = () => _service.ReadAsync(new UnplannedReceiptLineUploadQuery(1), "BOLT,1,1", 1024 * 1024 + 1, CancellationToken.None);
        var many = () => _service.ReadAsync(
            new UnplannedReceiptLineUploadQuery(1), string.Join("\n", Enumerable.Repeat("BOLT,1,1", 1001)), 9009, CancellationToken.None);

        (await big.Should().ThrowAsync<BadRequestException>()).Which.Args.Should().Equal(1024 * 1024, 1000);
        (await big.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("MM-E-209");
        (await many.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("MM-E-209");
    }
}
