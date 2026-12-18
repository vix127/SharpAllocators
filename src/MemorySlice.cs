// Copyright (c) 2026 Viktor Stojanović. All rights reserved.
// Licensed under the MIT License. See LICENSE.txt in the project root for license information.

namespace SharpAllocators;

/// <summary>
/// A lightweight, non-owning view over a contiguous block of unmanaged memory, pairing
/// a pointer to the first element with an element count.
/// </summary>
/// <typeparam name="T">The unmanaged type of the elements in the memory block.</typeparam>
/// <remarks>
/// <para>
/// A slice does not allocate, free, or track the lifetime of the memory it refers to.
/// It is typically returned by an <see cref="IAllocator"/> implementation after a successful
/// allocation or reallocation, and the caller must keep the underlying block alive and
/// dispose of it through the allocator that produced it.
/// </para>
/// <para>
/// No bounds checking is performed: the slice only records the pointer and length that were
/// supplied to it. Reading past the end of the block is undefined behavior. Use
/// <see cref="LongSpan{T}"/> when bounds-checked indexing is required.
/// </para>
/// </remarks>
public readonly unsafe struct MemorySlice<T> : IMemorySlice<T, nuint>
    where T : unmanaged
{
    /// <summary>
    /// Gets the pointer to the first element of the memory block.
    /// </summary>
    /// <value>
    /// A pointer to the start of the block, or <see langword="null"/> for a default-initialized slice.
    /// </value>
    public T* Pointer { get; }

    /// <summary>
    /// Gets the number of elements of type <typeparamref name="T"/> in the memory block.
    /// </summary>
    /// <value>The element count. A default-initialized slice has a length of zero.</value>
    public nuint Length { get; }

    /// <summary>
    /// Gets the total size of the memory block in bytes, computed as <see cref="Length"/>
    /// multiplied by the size of <typeparamref name="T"/>.
    /// </summary>
    /// <value>The size of the block in bytes.</value>
    /// <remarks>
    /// The multiplication is unchecked and can overflow for very large element counts.
    /// </remarks>
    public nuint ByteLength => Length * (nuint)sizeof(T);

    /// <summary>
    /// Initializes a new instance of the <see cref="MemorySlice{T}"/> struct that refers to
    /// the specified memory block.
    /// </summary>
    /// <param name="pointer">A pointer to the first element of the memory block, or <see langword="null"/> to represent an empty block.</param>
    /// <param name="length">The number of elements of type <typeparamref name="T"/> available at <paramref name="pointer"/>.</param>
    /// <remarks>
    /// The constructor performs no validation. It neither checks that <paramref name="pointer"/>
    /// is non-null when <paramref name="length"/> is greater than zero nor that the memory is large enough.
    /// </remarks>
    public MemorySlice(T* pointer, nuint length)
    {
        Pointer = pointer;
        Length = length;
    }

    /// <summary>
    /// Deconstructs this slice into its pointer and length components, enabling tuple-style
    /// deconstruction syntax such as <c>var (pointer, length) = slice;</c>.
    /// </summary>
    /// <param name="pointer">When this method returns, contains the value of <see cref="Pointer"/>.</param>
    /// <param name="length">When this method returns, contains the value of <see cref="Length"/>.</param>
    public void Deconstruct(out T* pointer, out nuint length)
    {
        pointer = Pointer;
        length = Length;
    }
}
