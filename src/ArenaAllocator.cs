// Copyright (c) 2026 Viktor Stojanović. All rights reserved.
// Licensed under the MIT License. See LICENSE.txt in the project root for license information.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SharpAllocators;

/// <summary>
/// An arena allocator that allocates a large block of native memory upfront
/// and hands out slices via bump-pointer allocation. All allocations can be
/// freed at once by calling <see cref="Reset"/>.
/// </summary>
/// <remarks>
/// <para>
/// Allocations are served sequentially from the current chunk. When the current chunk cannot
/// satisfy a request, a new chunk is appended to a linked list, with a capacity of either twice
/// the previous chunk's capacity or the requested size, whichever is larger. Chunks are never
/// released individually until <see cref="Dispose"/> is called.
/// </para>
/// <para>
/// The arena keeps its bookkeeping in unmanaged memory and is a value type wrapping a single
/// pointer; instances are cheap to copy, but all copies share the same state. The allocator
/// is not thread-safe.
/// </para>
/// </remarks>
public readonly unsafe struct ArenaAllocator : IAllocator, IDisposable
{
    private readonly ArenaState* _state;

    /// <summary>Creates a new arena allocator with the specified initial capacity.</summary>
    /// <param name="initialCapacityBytes">
    /// Initial capacity in bytes for the first chunk. If zero, a default of 4096 bytes is used.
    /// </param>
    /// <returns>A new <see cref="ArenaAllocator"/> instance.</returns>
    /// <exception cref="OutOfMemoryException">Thrown when the native memory for the arena state or the initial chunk cannot be allocated.</exception>
    public static ArenaAllocator Create(nuint initialCapacityBytes)
    {
        if (initialCapacityBytes == 0)
        {
            initialCapacityBytes = 4096; // Default to 4KB
        }

        var state = (ArenaState*)NativeMemory.Alloc((nuint)sizeof(ArenaState));
        state->CurrentChunk = (byte*)NativeMemory.Alloc(initialCapacityBytes);
        state->CurrentOffset = 0;
        state->Capacity = initialCapacityBytes;
        state->Next = null;

        return new ArenaAllocator(state);
    }

    private ArenaAllocator(ArenaState* state)
    {
        _state = state;
    }

    /// <summary>Gets the total number of bytes allocated in this arena.</summary>
    /// <value>
    /// The sum of the bytes handed out across all chunks. The value is reset to zero by
    /// <see cref="Reset"/> and increases as new allocations are made.
    /// </value>
    public nuint AllocatedBytes
    {
        get
        {
            nuint total = 0;
            var chunk = _state;
            while (chunk != null)
            {
                total += chunk->CurrentOffset;
                chunk = chunk->Next;
            }
            return total;
        }
    }

    /// <summary>Gets the total capacity of this arena in bytes.</summary>
    /// <value>
    /// The sum of the capacities of all chunks allocated so far, including chunks added as
    /// the arena grew. The capacity never decreases after <see cref="Reset"/>.
    /// </value>
    public nuint CapacityBytes
    {
        get
        {
            nuint total = 0;
            var chunk = _state;
            while (chunk != null)
            {
                total += chunk->Capacity;
                chunk = chunk->Next;
            }
            return total;
        }
    }

    /// <summary>Resets the arena, freeing all allocations at once.</summary>
    /// <remarks>
    /// <para>
    /// This does not actually free the underlying native memory; the offsets of every chunk
    /// are set back to zero, and the memory will be reused for subsequent allocations.
    /// Because all chunks are visited, the cost is proportional to the number of chunks
    /// rather than the number of allocations.
    /// </para>
    /// <para>
    /// Every slice and pointer previously returned by this arena becomes invalid after this call.
    /// </para>
    /// </remarks>
    public void Reset()
    {
        var chunk = _state;
        while (chunk != null)
        {
            chunk->CurrentOffset = 0;
            chunk = chunk->Next;
        }
    }

    /// <summary>Frees all native memory associated with this arena.</summary>
    /// <remarks>
    /// After calling this, the arena cannot be used anymore. All pointers and slices previously
    /// returned by the arena become dangling and must not be accessed.
    /// <see cref="Dispose"/> does not clear the arena's internal state, so it must be called
    /// exactly once for each arena created with <see cref="Create"/>; calling it more than once
    /// results in undefined behavior.
    /// </remarks>
    public void Dispose()
    {
        var chunk = _state;
        while (chunk != null)
        {
            var next = chunk->Next;
            NativeMemory.Free(chunk->CurrentChunk);
            NativeMemory.Free(chunk);
            chunk = next;
        }
    }

    /// <summary>
    /// Allocates a contiguous block of unmanaged memory for the specified number of elements
    /// from the arena.
    /// </summary>
    /// <typeparam name="T">The unmanaged type of elements to allocate.</typeparam>
    /// <param name="elementCount">The number of elements of type <typeparamref name="T"/> to allocate.</param>
    /// <returns>
    /// A <see cref="MemorySlice{T}"/> representing the allocated block. The returned memory is
    /// not zero-initialized.
    /// </returns>
    /// <exception cref="OutOfMemoryException">Thrown when a new chunk or its backing native memory cannot be allocated.</exception>
    /// <remarks>
    /// <para>
    /// The request is satisfied from the first chunk with enough remaining space. If no chunk
    /// can fit the request, a new chunk is appended with a capacity of either twice the last
    /// chunk's capacity or the requested size, whichever is larger.
    /// </para>
    /// <para>
    /// Blocks are placed at the current offset of the selected chunk, with the byte size rounded
    /// up to a multiple of <c>sizeof(T)</c>. The byte count is computed without overflow checking.
    /// Allocated blocks are never reused until <see cref="Reset"/> or <see cref="Dispose"/> is called.
    /// </para>
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MemorySlice<T> Allocate<T>(nuint elementCount) where T : unmanaged
    {
        var byteCount = elementCount * (nuint)sizeof(T);
        var alignedByteCount = AlignUp(byteCount, (nuint)sizeof(T));

        var chunk = _state;
        while (true)
        {
            var remaining = chunk->Capacity - chunk->CurrentOffset;
            if (alignedByteCount <= remaining)
            {
                var pointer = chunk->CurrentChunk + chunk->CurrentOffset;
                chunk->CurrentOffset += alignedByteCount;
                return new MemorySlice<T>((T*)pointer, elementCount);
            }

            if (chunk->Next == null)
            {
                // Allocate new chunk with at least the requested size or double the current capacity
                var newCapacity = chunk->Capacity * 2;
                if (newCapacity < alignedByteCount)
                {
                    newCapacity = alignedByteCount;
                }

                var newChunk = (ArenaState*)NativeMemory.Alloc((nuint)sizeof(ArenaState));
                newChunk->CurrentChunk = (byte*)NativeMemory.Alloc(newCapacity);
                newChunk->CurrentOffset = 0;
                newChunk->Capacity = newCapacity;
                newChunk->Next = null;
                chunk->Next = newChunk;
            }

            chunk = chunk->Next;
        }
    }

    /// <summary>
    /// Frees an individual allocation. This implementation is a no-op.
    /// </summary>
    /// <typeparam name="T">The unmanaged type of elements that were allocated.</typeparam>
    /// <param name="pointer">Ignored. The pointer is not validated and no memory is released.</param>
    /// <remarks>
    /// A bump-pointer arena cannot reclaim individual blocks. To release all allocations at once,
    /// call <see cref="Reset"/>; to release the arena's native memory, call <see cref="Dispose"/>.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Free<T>(T* pointer) where T : unmanaged
    {
        // No-op for arena allocator. Use Reset() to free all allocations.
        // Individual frees are not supported in a bump-pointer arena.
    }

    /// <summary>
    /// Allocates a new block of the specified length from the arena. The previous contents are
    /// not copied.
    /// </summary>
    /// <typeparam name="T">The unmanaged type of elements in the block.</typeparam>
    /// <param name="pointer">
    /// Ignored, other than accepting <see langword="null"/>. The arena does not track the length
    /// of earlier allocations, so it cannot copy data from this pointer.
    /// </param>
    /// <param name="newLength">The number of elements of type <typeparamref name="T"/> to allocate in the new block.</param>
    /// <returns>A <see cref="MemorySlice{T}"/> for the newly allocated block.</returns>
    /// <exception cref="OutOfMemoryException">Thrown when a new chunk or its backing native memory cannot be allocated.</exception>
    /// <remarks>
    /// <para>
    /// Because the arena does not record the size of previous allocations, this method cannot
    /// preserve the old contents. If the data must be retained, copy it from the old block into
    /// the returned slice before discarding the old pointer.
    /// </para>
    /// <para>
    /// The previous block is not freed; it remains allocated until <see cref="Reset"/> or
    /// <see cref="Dispose"/> is called.
    /// </para>
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MemorySlice<T> Reallocate<T>(T* pointer, nuint newLength) where T : unmanaged
    {
        // For arena allocator, we can't easily reallocate in place.
        // Allocate new memory and copy.
        var newSlice = Allocate<T>(newLength);
        if (newLength > 0 && pointer != null)
        {
            // We don't know the old length, so we can't safely copy.
            // This is a limitation of the arena allocator.
        }
        return newSlice;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static nuint AlignUp(nuint value, nuint alignment)
    {
        return (value + alignment - 1) & ~(alignment - 1);
    }

    // Unmanaged struct allocated in native memory to avoid GC pressure
    [StructLayout(LayoutKind.Sequential)]
    private struct ArenaState
    {
        public byte* CurrentChunk;
        public nuint CurrentOffset;
        public nuint Capacity;
        public ArenaState* Next;
    }
}
