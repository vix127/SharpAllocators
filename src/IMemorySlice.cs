// Copyright (c) 2026 Viktor Stojanović. All rights reserved.
// Licensed under the MIT License. See LICENSE.txt in the project root for license information.

namespace SharpAllocators;

/// <summary>
/// Defines a non-owning view over a contiguous block of unmanaged memory, exposing the
/// block's base pointer and its element count.
/// </summary>
/// <typeparam name="TElement">The unmanaged type of the elements referenced by the slice.</typeparam>
/// <typeparam name="TLength">The unmanaged integral type used to express the element count, such as <see cref="nuint"/> or <see cref="long"/>.</typeparam>
/// <remarks>
/// <para>
/// A memory slice is a lightweight value that combines a pointer with an element count.
/// It never owns the memory it refers to: allocating and freeing the underlying block
/// remains the responsibility of the code that created the slice.
/// </para>
/// <para>
/// A slice performs no validation. Nothing verifies that <see cref="Length"/> elements are
/// actually readable or writable at <see cref="Pointer"/>; keeping the range valid for the
/// lifetime of the slice is the caller's responsibility.
/// </para>
/// </remarks>
public unsafe interface IMemorySlice<TElement, TLength>
    where TElement : unmanaged
    where TLength  : unmanaged
{
    /// <summary>
    /// Gets the pointer to the first element of the memory block.
    /// </summary>
    /// <value>
    /// A <typeparamref name="TElement"/> pointer that is either <see langword="null"/>
    /// or points to the start of a block holding at least <see cref="Length"/> elements.
    /// </value>
    public TElement* Pointer { get; }

    /// <summary>
    /// Gets the number of elements of type <typeparamref name="TElement"/> in the memory block.
    /// </summary>
    /// <value>The element count, expressed as <typeparamref name="TLength"/>.</value>
    public TLength Length { get; }
}
