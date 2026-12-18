using MediatR;
using TicketHub.Business.Signing;

namespace TicketHub.Business.TicketConfigs.Queries;

/// <summary>Lấy khóa công khai dùng để kiểm tra chữ ký XML.</summary>
public class GetSigningPublicKeyQuery : IRequest<SigningPublicKeyDto>
{
    /// <summary>Tên thuật toán ký, theo cách gọi của chuẩn XML-DSig.</summary>
    public const string Algorithm = "RSA-SHA256";

    /// <summary>Xử lý <see cref="GetSigningPublicKeyQuery"/>.</summary>
    public class Handler(IXmlSignatureService signer) : IRequestHandler<GetSigningPublicKeyQuery, SigningPublicKeyDto>
    {
        public Task<SigningPublicKeyDto> Handle(GetSigningPublicKeyQuery request, CancellationToken cancellationToken) =>
            Task.FromResult(new SigningPublicKeyDto { KeyId = signer.KeyId, Algorithm = Algorithm, PublicKeyPem = signer.PublicKeyPem });
    }
}