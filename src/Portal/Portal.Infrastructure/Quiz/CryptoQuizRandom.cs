using System.Security.Cryptography;
using Portal.Core.Quiz;

namespace Portal.Infrastructure.Quiz;

/// <summary>Randomness for drawing and shuffling from the cryptographic generator (decision 51), so nobody can predict the next questions.</summary>
public sealed class CryptoQuizRandom : IQuizRandom
{
    public double NextUniform()
    {
        Span<byte> bytes = stackalloc byte[8];
        double value;
        do
        {
            RandomNumberGenerator.Fill(bytes);
            value = (BitConverter.ToUInt64(bytes) >> 11) / (double)(1UL << 53);
        }
        while (value <= 0);

        return value;
    }
}
