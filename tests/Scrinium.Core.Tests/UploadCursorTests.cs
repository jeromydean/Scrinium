using Scrinium.Core.Uploads;

namespace Scrinium.Core.Tests;

public class UploadCursorTests
{
  [Fact]
  public void Encode_ThenTryDecode_GivesTheSameCursor()
  {
    UploadCursor cursor = new(new DateTime(2026, 12, 22, 14, 6, 2, 123, DateTimeKind.Utc).AddTicks(4), 3);

    Assert.True(UploadCursor.TryDecode(cursor.Encode(), out UploadCursor? read));

    Assert.Equal(cursor, read);
    Assert.Equal(DateTimeKind.Utc, read.CreatedAt.Kind);
  }

  [Fact]
  public void Encode_Cursor_IsUrlSafe()
  {
    string token = new UploadCursor(DateTime.MaxValue, int.MaxValue).Encode();

    Assert.Equal(Uri.EscapeDataString(token), token);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("not base64!")]
  [InlineData("MTIz")]
  [InlineData("YWJjLjE")]
  [InlineData("MTIzLjA")]
  [InlineData("MTIzLi0x")]
  [InlineData("OTk5OTk5OTk5OTk5OTk5OTk5OS4x")]
  public void TryDecode_SomethingElse_ReturnsFalse(string? token)
  {
    Assert.False(UploadCursor.TryDecode(token, out UploadCursor? cursor));
    Assert.Null(cursor);
  }

  [Fact]
  public void TryDecode_TooLong_ReturnsFalse()
  {
    Assert.False(UploadCursor.TryDecode(new string('A', 65), out _));
  }
}