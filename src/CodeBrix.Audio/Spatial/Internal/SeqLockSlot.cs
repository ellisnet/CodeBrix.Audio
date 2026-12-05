using System.Threading;

namespace CodeBrix.Audio.Spatial.Internal;

/// <summary>
/// Hands a value of any size from control threads to the audio thread without tearing and without
/// either side blocking: a sequence lock.
/// </summary>
/// <typeparam name="T">The value.</typeparam>
/// <remarks>
/// Writers must be serialised by their caller (they all hold the owner's control lock). The
/// reader never waits: if a write is in progress it gets false and keeps using the last value it
/// read, picking the new one up at its next attempt (the next sub-block).
/// </remarks>
internal sealed class SeqLockSlot<T> where T : struct
{
    private int sequence;
    private T value;

    /// <summary>Publishes a value. Callers serialise writes among themselves.</summary>
    /// <param name="newValue">The value.</param>
    public void Write(in T newValue)
    {
        Interlocked.Increment(ref sequence);
        value = newValue;
        Interlocked.Increment(ref sequence);
    }

    /// <summary>Reads the latest complete value, without waiting.</summary>
    /// <param name="result">The value read; unchanged when false is returned.</param>
    /// <returns>False when a write was in progress on every attempt.</returns>
    public bool TryRead(ref T result)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            int before = Volatile.Read(ref sequence);
            if ((before & 1) != 0)
            {
                continue;
            }
            T copy = value;
            Interlocked.MemoryBarrier();
            if (Volatile.Read(ref sequence) == before)
            {
                result = copy;
                return true;
            }
        }
        return false;
    }
}
