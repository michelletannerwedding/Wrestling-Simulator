using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace WrestlingSim.Engine;

/// <summary>
/// Repeatable luck. Each number comes from a text key, and the booking is not part of the key,
/// so reloading or changing a booking never buys a new roll.
/// </summary>
public sealed class Luck(string saveSeed, string show, string segment, string rulesVersion)
{
    static double UniformOf(string key) =>
        (BinaryPrimitives.ReadUInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(key))) >> 11) / 9007199254740992.0;

    public double Uniform(string stream, bool wholeShow = false) =>
        UniformOf($"{saveSeed}|{show}|{(wholeShow ? "show" : segment)}|{rulesVersion}|{stream}");

    public double Normal(string stream, double limit, bool wholeShow = false)
    {
        double u = 1 - Uniform(stream + ":a", wholeShow), v = Uniform(stream + ":b", wholeShow);
        return Calc.Clamp(Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v), -limit, limit);
    }
}
