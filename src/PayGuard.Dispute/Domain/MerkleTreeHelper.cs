using System.Security.Cryptography;

namespace PayGuard.Dispute.Domain;

/// <summary>
/// Deterministic SHA-256 merkle root over a set of per-item leaf hashes (tamper-evident
/// integrity anchor for dispute evidence, spec §...). The caller hashes each evidence /
/// message / resolution item into its own leaf; this helper combines them into a single
/// root. Leaves are ordered deterministically by hash, and an odd level duplicates its
/// last leaf, so the root is independent of insertion order.
///
/// Returns a lowercase 64-char hex string (no "0x" prefix) to match the
/// <c>EvidenceMerkleRoot</c> / <c>EvidenceMerkleRootAtProposal</c> columns, whose
/// max length is 64.
/// </summary>
public static class MerkleTreeHelper
{
    private const string EmptyRoot = "0000000000000000000000000000000000000000000000000000000000000000";

    /// <summary>
    /// Computes the merkle root over the given leaf hashes. Blank leaves are ignored; an
    /// empty set yields the all-zero sentinel root.
    /// </summary>
    public static string ComputeRoot(IEnumerable<string> leafHashes)
    {
        var leaves = leafHashes
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .OrderBy(h => h, StringComparer.Ordinal)
            .Select(Convert.FromHexString)
            .ToList();

        if (leaves.Count == 0)
            return EmptyRoot;

        var level = leaves;
        while (level.Count > 1)
        {
            var next = new List<byte[]>();
            for (var i = 0; i < level.Count; i += 2)
            {
                var left = level[i];
                var right = i + 1 < level.Count ? level[i + 1] : left;
                var combined = new byte[left.Length + right.Length];
                left.CopyTo(combined, 0);
                right.CopyTo(combined, left.Length);
                next.Add(SHA256.HashData(combined));
            }
            level = next;
        }

        return Convert.ToHexString(level[0]).ToLowerInvariant();
    }

    /// <summary>SHA-256 of a string, as a lowercase 64-char hex digest.</summary>
    public static string Hash(string input)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(input);
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}
