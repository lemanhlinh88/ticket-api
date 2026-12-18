namespace TicketHub.UnitTests;

/// <summary>Đồng hồ đứng yên ở một thời điểm do test chọn, để cấp token "trong quá khứ" mà không phải chờ.</summary>
internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}