// Copyright (c) 2026 Viktor Stojanović. All rights reserved.
// Licensed under the MIT License. See LICENSE.txt in the project root for license information.

using System;
using System.Runtime.CompilerServices;

namespace SharpAllocators;

/// <summary>
/// A fixed-capacity bump allocator that hands out contiguous slices of memory from a single
/// block of memory allocated up front.
/// </summary>
/// <remarks>
/// <para>
/// The arena takes one block of <c>sizeInBytes</c> bytes from a backing <see cref="IAllocator"/>
/// when it is constructed, and then serves allocations by bumping a cursor forward from the
/// first byte of that block. Every allocation returns the next free region, so allocations are
/// contiguous and in increasing address order.
/// </para>
/// <para>
/// The arena never grows. When the requested allocation does not fit in the remaining space,
/// <see cref="Allocate{T}(nuint)"/> throws an <see cref="OutOfMemoryException"/> and leaves the
/// arena unchanged.
/// </para>
/// <para>
/// Individual allocations cannot be released: <see cref="Free{T}(T*)"/> is a no-op. Use
/// <see cref="Reset"/> to rewind the cursor and reuse the block, or <see cref="Dispose"/> to
/// return the whole block to the backing allocator.
/// </para>
/// <para>
/// The arena is not thread-safe. Instances of this type are meant to be confined to a single
/// thread or externally synchronized.
/// </para>
/// </remarks>
public sealed unsafe class ArenaAllocator : IAllocator, IDisposable
{
    private readonly IAllocator _backingAllocator;
    private readonly byte* _base;
    private readonly nuint _capacity;
    private nuint _offset;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArenaAllocator"/> class with the specified
    /// capacity, taking the underlying block of memory from the specified backing allocator.
    /// </summary>
    /// <param name="sizeInBytes">
    /// The total capacity of the arena in bytes. Must be greater than zero.
    /// </param>
    /// <param name="backingAllocator">
    /// The allocator that provides the underlying block of memory. The arena requests the whole
    /// block in a single allocation when it is constructed and returns it on <see cref="Dispose"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="backingAllocator"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="sizeInBytes"/> is zero.</exception>
    /// <exception cref="OutOfMemoryException">Thrown when the backing allocator cannot satisfy the request for the whole block.</exception>
    public ArenaAllocator(nuint sizeInBytes, IAllocator backingAllocator)
    {
        ArgumentNullException.ThrowIfNull(backingAllocator);

        if (sizeInBytes is 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeInBytes), sizeInBytes, "The arena capacity must be greater than zero.");
        }

        _backingAllocator = backingAllocator;
        _capacity = sizeInBytes;
        _base = backingAllocator.Allocate<byte>(sizeInBytes).Pointer;
        _offset = 0;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ArenaAllocator"/> class with the specified
    /// capacity, backed by a <see cref="NativeAllocator"/>.
    /// </summary>
    /// <param name="sizeInBytes">
    /// The total capacity of the arena in bytes. Must be greater than zero.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="sizeInBytes"/> is zero.</exception>
    /// <exception cref="OutOfMemoryException">Thrown when the underlying allocation fails.</exception>
    public ArenaAllocator(nuint sizeInBytes)
        : this(sizeInBytes, new NativeAllocator())
    {
    }

    /// <summary>
    /// Gets the total capacity of the arena in bytes.
    /// </summary>
    /// <value>
    /// The number of bytes the arena was created with. The capacity never changes; the arena
    /// does not grow.
    /// </value>
    public nuint Capacity => _capacity;

    /// <summary>
    /// Gets the number of bytes handed out by the arena so far.
    /// </summary>
    /// <value>
    /// The distance in bytes from the start of the underlying block to the end of the most
    /// recently allocated region. This includes any alignment padding inserted between
    /// allocations. The value is reset to zero by <see cref="Reset"/>.
    /// </value>
    public nuint AllocatedBytes => _offset;

    /// <summary>
    /// Gets the number of bytes still available in the arena.
    /// </summary>
    /// <value>
    /// The difference between <see cref="Capacity"/> and <see cref="AllocatedBytes"/>. The value
    /// is an upper bound: a single allocation may still fail if it does not fit after alignment.
    /// </value>
    public nuint RemainingBytes => _capacity - _offset;

    /// <summary>
    /// Allocates a contiguous block of unmanaged memory for the specified number of elements
    /// from the arena.
    /// </summary>
    /// <typeparam name="T">The unmanaged type of elements to allocate.</typeparam>
    /// <param name="elementCount">The number of elements of type <typeparamref name="T"/> to allocate.</param>
    /// <returns>
    /// A <see cref="MemorySlice{T}"/> pointing at the next free region of the arena, with a
    /// length of <paramref name="elementCount"/>. The returned memory is not zero-initialized.
    /// </returns>
    /// <exception cref="ObjectDisposedException">Thrown when the arena has been disposed.</exception>
    /// <exception cref="OutOfMemoryException">
    /// Thrown when the request does not fit in the remaining space of the arena.
    /// </exception>
    /// <remarks>
    /// <para>
    /// The returned region starts at the first address in the arena that is suitably aligned for
    /// <typeparamref name="T"/>, which may be preceded by padding bytes. The arena's cursor then
    /// advances past the returned region, so the next allocation starts immediately after it.
    /// </para>
    /// <para>
    /// Requesting zero elements returns an empty slice at the current cursor position and
    /// consumes no space.
    /// </para>
    /// <para>
    /// When the request does not fit, the arena is left unchanged and the exception is thrown.
    /// </para>
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MemorySlice<T> Allocate<T>(nuint elementCount) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var alignment = (nuint)sizeof(T);
        var baseAddress = (nuint)_base;
        var endAddress = baseAddress + _capacity;
        var currentAddress = baseAddress + _offset;

        var remainder = currentAddress % alignment;
        var alignedAddress = remainder is 0 ? currentAddress : currentAddress + (alignment - remainder);

        if (alignedAddress > endAddress)
        {
            throw new OutOfMemoryException($"The arena cannot satisfy an allocation of {elementCount} elements of type {typeof(T).Name}: only {RemainingBytes} bytes remain.");
        }

        if (elementCount is 0)
        {
            return new MemorySlice<T>((T*)alignedAddress, 0);
        }

        var availableBytes = endAddress - alignedAddress;

        if (elementCount > availableBytes / alignment)
        {
            throw new OutOfMemoryException($"The arena cannot satisfy an allocation of {elementCount} elements of type {typeof(T).Name}: only {availableBytes} bytes remain.");
        }

        var byteCount = elementCount * alignment;
        _offset = (alignedAddress - baseAddress) + byteCount;

        return new MemorySlice<T>((T*)alignedAddress, elementCount);
    }

    /// <summary>
    /// Does nothing.
    /// </summary>
    /// <typeparam name="T">The unmanaged type of elements that were allocated.</typeparam>
    /// <param name="pointer">
    /// The pointer that would have been freed. It is ignored and is never validated.
    /// </param>
    /// <remarks>
    /// <para>
    /// A bump allocator cannot release individual blocks, because the space they occupy may
    /// already have been handed out to later allocations. To release every allocation at once,
    /// call <see cref="Reset"/>; to release the arena's underlying block, call <see cref="Dispose"/>.
    /// </para>
    /// <para>
    /// This method never throws, including after the arena has been disposed.
    /// </para>
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Free<T>(T* pointer) where T : unmanaged
    {
    }

    /// <summary>
    /// Always throws <see cref="NotSupportedException"/>.
    /// </summary>
    /// <typeparam name="T">The unmanaged type of elements in the memory block.</typeparam>
    /// <param name="pointer">The pointer that would have been resized. It is ignored.</param>
    /// <param name="elementCount">The requested number of elements. It is ignored.</param>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    /// <remarks>
    /// The arena does not record the size of previous allocations, so it cannot copy the contents
    /// of a block into a resized one. Requesting a new block through <see cref="Allocate{T}(nuint)"/>
    /// and copying the data by hand is the supported alternative.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MemorySlice<T> Reallocate<T>(T* pointer, nuint elementCount) where T : unmanaged
    {
        throw new NotSupportedException($"{nameof(ArenaAllocator)} does not support reallocation. Allocate a new block and copy the data manually.");
    }

    /// <summary>
    /// Rewinds the arena to the beginning of the underlying block, releasing every allocation
    /// made so far while keeping the block itself allocated.
    /// </summary>
    /// <exception cref="ObjectDisposedException">Thrown when the arena has been disposed.</exception>
    /// <remarks>
    /// <para>
    /// The contents of the underlying block are left untouched, so a subsequent allocation may
    /// observe data from before the reset. The arena should be zeroed explicitly if stale data
    /// must not be visible.
    /// </para>
    /// <para>
    /// Every slice and pointer previously returned by this arena is invalidated by this call.
    /// </para>
    /// </remarks>
    public void Reset()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _offset = 0;
    }

    /// <summary>
    /// Returns the underlying block of memory to the backing allocator and releases the arena.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Calling this method more than once has no effect. After the first call, the arena cannot
    /// be used anymore and any further use throws an <see cref="ObjectDisposedException"/>.
    /// </para>
    /// <para>
    /// Every slice and pointer previously returned by this arena becomes dangling and must not be
    /// accessed.
    /// </para>
    /// </remarks>
    public void Dispose()
    {
        ReleaseNativeMemory();

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases the underlying block of memory if the arena was not disposed explicitly.
    /// </summary>
    /// <remarks>
    /// This finalizer exists only as a safety net against leaking the underlying block when the
    /// arena is garbage collected without being disposed. Prefer calling <see cref="Dispose"/>
    /// explicitly, which also runs at a predictable point in time.
    /// </remarks>
    ~ArenaAllocator()
    {
        try
        {
            ReleaseNativeMemory();
        }
        catch
        {
            // A finalizer must never throw, as an escaping exception would terminate the process.
        }
    }

    private void ReleaseNativeMemory()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_base is not null)
        {
            _backingAllocator.Free<byte>(_base);
        }
    }
}
