// Copyright (c) 2026 Viktor Stojanović. All rights reserved.
// Licensed under the MIT License. See LICENSE.txt in the project root for license information.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SharpAllocators;

/// <summary>
/// An <see cref="IAllocator"/> implementation that forwards directly to <see cref="NativeMemory"/>
/// to allocate, free, and reallocate unmanaged memory blocks.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="NativeAllocator"/> is a stateless value type: every operation maps to a single
/// <see cref="NativeMemory"/> call, so any instance can free or reallocate memory obtained from
/// any other instance.
/// </para>
/// <para>
/// Memory returned by <see cref="Allocate{T}(nuint)"/> is uninitialized, matching the behavior
/// of <see cref="NativeMemory.Alloc(nuint)"/>. Use <see cref="NativeMemory.Clear"/> or initialize
/// the elements explicitly if zeroed memory is required.
/// </para>
/// </remarks>
public readonly unsafe struct NativeAllocator : IAllocator
{
    /// <summary>
    /// Allocates a contiguous block of uninitialized unmanaged memory for the specified
    /// number of elements.
    /// </summary>
    /// <typeparam name="T">The unmanaged type of elements to allocate.</typeparam>
    /// <param name="elementCount">The number of elements of type <typeparamref name="T"/> to allocate.</param>
    /// <returns>A <see cref="MemorySlice{T}"/> pointing to the allocated memory with a length of <paramref name="elementCount"/>.</returns>
    /// <exception cref="OutOfMemoryException">Thrown when the underlying allocation fails.</exception>
    /// <remarks>
    /// The total size in bytes (<paramref name="elementCount"/> multiplied by <c>sizeof(T)</c>) is
    /// computed without overflow checking. Passing zero is forwarded to <see cref="NativeMemory.Alloc(nuint)"/>
    /// and yields a valid pointer that must not be dereferenced but must still be freed.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MemorySlice<T> Allocate<T>(nuint elementCount) where T : unmanaged
    {
        var pointer = (T*)NativeMemory.Alloc(elementCount * (nuint)sizeof(T));

        return new(pointer, elementCount);
    }

    /// <summary>
    /// Frees a block of unmanaged memory previously allocated by this allocator.
    /// </summary>
    /// <typeparam name="T">The unmanaged type of elements that were allocated.</typeparam>
    /// <param name="pointer">A pointer to the block to free. If <see langword="null"/>, the call has no effect.</param>
    /// <remarks>
    /// The pointer must have been returned by <see cref="Allocate{T}(nuint)"/> or
    /// <see cref="Reallocate{T}(T*, nuint)"/>. Freeing an invalid pointer or freeing the same
    /// block twice results in undefined behavior.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Free<T>(T* pointer) where T : unmanaged
    {
        NativeMemory.Free(pointer);
    }

    /// <summary>
    /// Resizes a block of unmanaged memory to the specified number of elements.
    /// </summary>
    /// <typeparam name="T">The unmanaged type of elements in the block.</typeparam>
    /// <param name="pointer">
    /// A pointer to the block to resize, or <see langword="null"/> to allocate a new block.
    /// Must have been returned by <see cref="Allocate{T}(nuint)"/> or <see cref="Reallocate{T}(T*, nuint)"/>.
    /// </param>
    /// <param name="newLength">The new number of elements of type <typeparamref name="T"/>.</param>
    /// <returns>
    /// A <see cref="MemorySlice{T}"/> for the resized block. The pointer may be the same as
    /// <paramref name="pointer"/> or may point to a new location when the block was moved.
    /// </returns>
    /// <exception cref="OutOfMemoryException">Thrown when the underlying reallocation fails.</exception>
    /// <remarks>
    /// <para>
    /// When the block is moved, the contents are preserved up to the minimum of the old and
    /// new sizes. Any newly added space is uninitialized. The original <paramref name="pointer"/>
    /// is invalid after this call, and the caller must use the returned slice instead.
    /// </para>
    /// <para>
    /// The total size in bytes (<paramref name="newLength"/> multiplied by <c>sizeof(T)</c>) is
    /// computed without overflow checking. Passing zero is forwarded to
    /// <see cref="NativeMemory.Realloc(void*, nuint)"/> and yields a valid pointer that must not be
    /// dereferenced but must still be freed.
    /// </para>
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MemorySlice<T> Reallocate<T>(T* pointer, nuint newLength) where T : unmanaged
    {
        var reallocatedPointer = (T*)NativeMemory.Realloc(pointer, newLength * (nuint)sizeof(T));

        return new(reallocatedPointer, newLength);
    }
}
