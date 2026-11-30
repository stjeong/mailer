using System.Text;

namespace MailClient.Services;

internal sealed class KoreanMailEncodingProvider : EncodingProvider
{
    internal static KoreanMailEncodingProvider Instance { get; } = new();

    // MimeKit resolves ks_c_5601-1987 and euc-kr to 51949.
    // Decode those mail labels with Windows-949, which also covers extended Hangul.
    public override Encoding? GetEncoding(int codepage) =>
        codepage == 51949 ? CodePagesEncodingProvider.Instance.GetEncoding(949) : null;

    public override Encoding? GetEncoding(string name) => null;
}
