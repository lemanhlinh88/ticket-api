using System.Net.Http.Headers;
using System.Text;
using Duende.IdentityModel;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketHub.Business.Auth.Commands;
using TicketHub.Business.Auth.Models;

namespace TicketHub.API.Controllers;

/// <summary>
/// Token endpoint theo OAuth 2.0 cho dịch vụ gọi dịch vụ (client credentials). Đường dẫn <c>/connect/token</c> theo quy ước chung của OIDC,
/// không có số phiên bản; dữ liệu gửi dạng form và phản hồi dùng tên trường snake_case đúng RFC 6749, nên khác quy ước JSON của các API còn lại.
/// </summary>
[ApiController]
[Route("connect")]
public class ConnectController(ISender sender) : ControllerBase
{
    /// <summary>Tên cách xác thực client bằng tiêu đề Authorization (Duende.IdentityModel chỉ có hằng cho Bearer, DPoP, PoP).</summary>
    private const string BasicScheme = "Basic";

    /// <summary>Các trường form của yêu cầu token. Tên trường theo chuẩn, lấy từ hằng của Duende.IdentityModel.</summary>
    public class TokenRequestForm
    {
        [FromForm(Name = OidcConstants.TokenRequest.GrantType)] public string? GrantType { get; set; }
        [FromForm(Name = OidcConstants.TokenRequest.ClientId)] public string? ClientId { get; set; }
        [FromForm(Name = OidcConstants.TokenRequest.ClientSecret)] public string? ClientSecret { get; set; }
        [FromForm(Name = OidcConstants.TokenRequest.Scope)] public string? Scope { get; set; }
    }

    /// <summary>
    /// POST /connect/token — client gửi client_id và client_secret trong tiêu đề Basic (khuyến nghị) hoặc trong thân form, không dùng cả hai.
    /// Thành công: 200 kèm access_token. Lỗi: 400 (invalid_request, unsupported_grant_type, invalid_scope) hoặc 401 (invalid_client).
    /// </summary>
    [HttpPost("token")]
    [AllowAnonymous]
    [Consumes("application/x-www-form-urlencoded")]
    public async Task<IActionResult> Token([FromForm] TokenRequestForm form, CancellationToken cancellationToken)
    {
        // RFC 6749 mục 5.1: phản hồi chứa token không được lưu đệm ở bất kỳ đâu.
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";

        bool basicUsed = TryReadBasicCredentials(out string? basicId, out string? basicSecret);

        if (basicUsed && (form.ClientId is not null || form.ClientSecret is not null))
        {
            // Dùng hai cách chứng minh cùng lúc: không rõ tin cách nào, nên từ chối (RFC 6749 mục 2.3).
            return OAuthError(OidcConstants.TokenErrors.InvalidRequest, basicUsed);
        }

        ClientCredentialsResult result = await sender.Send(
            new ClientCredentialsTokenCommand(
                form.GrantType,
                basicUsed ? basicId : form.ClientId,
                basicUsed ? basicSecret : form.ClientSecret,
                form.Scope),
            cancellationToken);

        return result.Token is not null ? Ok(result.Token) : OAuthError(result.Error!, basicUsed);
    }

    private IActionResult OAuthError(string error, bool basicUsed)
    {
        if (error != OidcConstants.TokenErrors.InvalidClient)
        {
            return BadRequest(new { error });
        }

        if (basicUsed)
        {
            // Client đã thử đăng nhập bằng tiêu đề Authorization thì bắt buộc kèm WWW-Authenticate (RFC 6749 mục 5.2).
            Response.Headers.WWWAuthenticate = BasicScheme;
        }

        return StatusCode(StatusCodes.Status401Unauthorized, new { error });
    }

    /// <summary>Đọc tiêu đề <c>Authorization: Basic base64(client_id:client_secret)</c>. Cả hai phần được mã hóa URL trước khi ghép (RFC 6749 mục 2.3.1).</summary>
    private bool TryReadBasicCredentials(out string? clientId, out string? clientSecret)
    {
        clientId = clientSecret = null;

        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out AuthenticationHeaderValue? header)
            || !string.Equals(header.Scheme, BasicScheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header.Parameter ?? string.Empty));
            int separator = decoded.IndexOf(':');

            if (separator > 0)
            {
                clientId = FormDecode(decoded[..separator]);
                clientSecret = FormDecode(decoded[(separator + 1)..]);
            }
        }
        catch (Exception exception) when (exception is FormatException or UriFormatException)
        {
            // Tiêu đề Basic hỏng: coi như đã thử đăng nhập mà thiếu thông tin, handler sẽ trả invalid_client.
        }

        return true;
    }

    /// <summary>Giải mã dạng application/x-www-form-urlencoded: dấu "+" là khoảng trắng (Uri.UnescapeDataString không tự đổi), còn "%2B" mới là dấu cộng thật.</summary>
    private static string FormDecode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));
}