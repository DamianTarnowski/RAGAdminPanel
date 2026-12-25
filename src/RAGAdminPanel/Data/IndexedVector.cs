namespace RAGAdminPanel.Data;

internal static class IndexedVector
{
    internal const int Dimension = 1536;

    // Cosine distance is undefined for the zero vector. Validate the part
    // that actually fits in storage, including when a larger vector is trimmed.
    internal static float[]? Prepare(float[]? input)
    {
        if (input is not { Length: > 0 }) return null;
        bool nonZero = false;
        foreach (float component in input.AsSpan(0, Math.Min(input.Length, Dimension)))
        {
            if (!float.IsFinite(component)) return null;
            nonZero |= component != 0;
        }
        return nonZero ? Normalize(input) : null;
    }

    internal static float[] Normalize(float[] input)
    {
        if (input.Length == Dimension) return input;
        var normalized = new float[Dimension];
        input.AsSpan(0, Math.Min(input.Length, Dimension)).CopyTo(normalized);
        return normalized;
    }
}
