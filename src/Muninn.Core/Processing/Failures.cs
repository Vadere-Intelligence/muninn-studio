namespace Muninn.Core.Processing;

/// <summary>Kinds of failure the callers react to (retry on the CPU, tell the person in plain words).</summary>
public static class Failures
{
    /// <summary>Out of memory: the process heap, or a GPU allocation of ONNX Runtime / CUDA (<c>BFCArena::AllocateRawInternal</c>, <c>CUDNN_STATUS_ALLOC_FAILED</c>).</summary>
    public static bool IsOutOfMemory(Exception? ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is OutOfMemoryException || Has(e.Message, "Failed to allocate memory") || Has(e.Message, "out of memory") || Has(e.Message, "CUDNN_STATUS_ALLOC_FAILED")
                || Has(e.Message, "CUBLAS_STATUS_ALLOC_FAILED") || Has(e.Message, "BFCArena"))
            {
                return true;
            }

            if (e is AggregateException aggregate && aggregate.InnerExceptions.Any(IsOutOfMemory))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Out of graphics memory (ONNX Runtime, CUDA): worth trying again on the CPU. A managed <see cref="OutOfMemoryException"/> is the process itself
    /// (a huge array), which the CPU would hit again.
    /// </summary>
    public static bool IsGpuOutOfMemory(Exception? ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is OutOfMemoryException)
            {
                return false;
            }

            if (e is AggregateException aggregate && aggregate.InnerExceptions.Any(inner => !IsGpuOutOfMemory(inner) && IsOutOfMemory(inner)))
            {
                return false;
            }
        }

        return IsOutOfMemory(ex);
    }

    private static bool Has(string? text, string what)
    {
        return text is not null && text.Contains(what, StringComparison.OrdinalIgnoreCase);
    }
}
