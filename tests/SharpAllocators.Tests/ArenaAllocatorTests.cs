// Copyright (c) 2026 Viktor Stojanović. All rights reserved.
// Licensed under the MIT License. See LICENSE.txt in the project root for license information.

using System;
using SharpAllocators;
using Xunit;

namespace SharpAllocators.Tests;

public unsafe class ArenaAllocatorTests
{
    [Fact]
    public void Constructor_ShouldAllocateTheWholeBlockFromTheBackingAllocator()
    {
        var backing = new RecordingAllocator();

        using var arena = new ArenaAllocator(400, backing);

        Assert.Equal(1, backing.AllocateCallCount);
        Assert.Equal((nuint)400, backing.LastRequestedSize);
        Assert.Equal((nuint)400, arena.Capacity);
        Assert.Equal((nuint)0, arena.AllocatedBytes);
        Assert.Equal((nuint)400, arena.RemainingBytes);
    }

    [Fact]
    public void Allocate_SequentialAllocations_ShouldFillTheArena()
    {
        using var arena = new ArenaAllocator(400);

        var integers = arena.Allocate<int>(50);
        var bytes = arena.Allocate<byte>(200);

        Assert.Equal((nuint)50, integers.Length);
        Assert.Equal((nuint)200, bytes.Length);
        Assert.Equal((nuint)400, arena.AllocatedBytes);
        Assert.Equal((nuint)0, arena.RemainingBytes);
    }

    [Fact]
    public void Allocate_SequentialAllocations_ShouldReturnContiguousMemory()
    {
        using var arena = new ArenaAllocator(400);

        var first = arena.Allocate<int>(50);
        var second = arena.Allocate<byte>(200);

        Assert.Equal((IntPtr)((byte*)first.Pointer + 200), (IntPtr)second.Pointer);
    }

    [Fact]
    public void Allocate_WhenTheArenaIsFull_ShouldThrowAndLeaveTheArenaUnchanged()
    {
        using var arena = new ArenaAllocator(400);

        arena.Allocate<int>(50);
        arena.Allocate<byte>(200);

        Assert.Throws<OutOfMemoryException>(() =>
        {
            arena.Allocate<byte>(1);
        });

        Assert.Equal((nuint)400, arena.AllocatedBytes);
    }

    [Fact]
    public void Allocate_RequestLargerThanTheArena_ShouldThrowAndLeaveTheArenaUnchanged()
    {
        using var arena = new ArenaAllocator(400);

        Assert.Throws<OutOfMemoryException>(() =>
        {
            arena.Allocate<byte>(401);
        });

        Assert.Equal((nuint)0, arena.AllocatedBytes);
        Assert.Equal((nuint)400, arena.RemainingBytes);
    }

    [Fact]
    public void Allocate_AfterAMisalignedAllocation_ShouldReturnAlignedMemory()
    {
        using var arena = new ArenaAllocator(400);

        var first = arena.Allocate<byte>(1);
        var second = arena.Allocate<int>(1);

        Assert.Equal(0UL, (ulong)(nuint)second.Pointer % 4);
        Assert.True((nuint)second.Pointer > (nuint)first.Pointer);
        Assert.Equal((nuint)((nuint)second.Pointer - (nuint)first.Pointer) + 4, arena.AllocatedBytes);
    }

    [Fact]
    public void Reset_ShouldRewindTheArenaAndAllowReuse()
    {
        using var arena = new ArenaAllocator(400);

        var first = arena.Allocate<int>(50);
        arena.Allocate<byte>(200);

        arena.Reset();

        Assert.Equal((nuint)0, arena.AllocatedBytes);
        Assert.Equal((nuint)400, arena.RemainingBytes);

        var reused = arena.Allocate<int>(50);

        Assert.Equal((IntPtr)first.Pointer, (IntPtr)reused.Pointer);
        Assert.Equal((nuint)200, arena.AllocatedBytes);
    }

    [Fact]
    public void Dispose_ShouldFreeTheBlockExactlyOnce()
    {
        var backing = new RecordingAllocator();
        var arena = new ArenaAllocator(400, backing);
        var basePointer = backing.LastAllocatedPointer;

        arena.Dispose();
        arena.Dispose();

        Assert.Equal(1, backing.FreeCallCount);
        Assert.Equal(basePointer, backing.LastFreedPointer);
    }

    [Fact]
    public void Allocate_AfterDispose_ShouldThrow()
    {
        var arena = new ArenaAllocator(400);
        arena.Dispose();

        Assert.Throws<ObjectDisposedException>(() =>
        {
            arena.Allocate<byte>(1);
        });
    }

    [Fact]
    public void Reset_AfterDispose_ShouldThrow()
    {
        var arena = new ArenaAllocator(400);
        arena.Dispose();

        Assert.Throws<ObjectDisposedException>(() =>
        {
            arena.Reset();
        });
    }

    [Fact]
    public void Free_ShouldNotChangeTheAllocatedBytes()
    {
        using var arena = new ArenaAllocator(400);

        var slice = arena.Allocate<int>(50);

        arena.Free(slice.Pointer);

        Assert.Equal((nuint)200, arena.AllocatedBytes);
    }

    [Fact]
    public void Reallocate_ShouldThrowNotSupportedException()
    {
        using var arena = new ArenaAllocator(400);

        var slice = arena.Allocate<int>(50);

        Assert.Throws<NotSupportedException>(() =>
        {
            arena.Reallocate(slice.Pointer, 100);
        });
    }

    [Fact]
    public void Allocate_ZeroElements_ShouldReturnAnEmptySliceAndConsumeNoSpace()
    {
        using var arena = new ArenaAllocator(400);

        var slice = arena.Allocate<byte>(0);

        Assert.Equal((nuint)0, slice.Length);
        Assert.Equal((nuint)0, arena.AllocatedBytes);
        Assert.Equal((nuint)400, arena.RemainingBytes);
    }

    [Fact]
    public void Allocate_OverACustomBackingAllocator_ShouldUseTheSuppliedAllocator()
    {
        var backing = new RecordingAllocator();

        using var arena = new ArenaAllocator(1024, backing);

        arena.Allocate<byte>(10);

        Assert.Equal(1, backing.AllocateCallCount);
        Assert.Equal((nuint)1024, backing.LastRequestedSize);
        Assert.Equal(0, backing.FreeCallCount);
    }

    [Fact]
    public void Allocate_OverAnOuterArena_ShouldLandInsideTheOuterArena()
    {
        using var outer = new ArenaAllocator(1024);
        var outerFirst = outer.Allocate<int>(1);
        var outerBase = (nuint)outerFirst.Pointer - 4;

        using var inner = new ArenaAllocator(256, outer);
        var innerSlice = inner.Allocate<byte>(10);

        Assert.True((nuint)innerSlice.Pointer >= outerBase);
        Assert.True((nuint)innerSlice.Pointer + 10 <= outerBase + 1024);
        Assert.Equal((nuint)4 + 256, outer.AllocatedBytes);
    }

    [Fact]
    public void Constructor_WithZeroSize_ShouldThrow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var arena = new ArenaAllocator(0);
        });
    }

    [Fact]
    public void Constructor_WithNullBackingAllocator_ShouldThrow()
    {
        Assert.Throws<ArgumentNullException>(() =>
        {
            using var arena = new ArenaAllocator(400, null!);
        });
    }

    /// <summary>
    /// An <see cref="IAllocator"/> that records how it is used, so tests can observe the
    /// interaction between an arena and the allocator backing it.
    /// </summary>
    private sealed class RecordingAllocator : IAllocator
    {
        private readonly IAllocator _inner = new NativeAllocator();

        public int AllocateCallCount { get; private set; }

        public int FreeCallCount { get; private set; }

        public nuint LastRequestedSize { get; private set; }

        public IntPtr LastAllocatedPointer { get; private set; }

        public IntPtr LastFreedPointer { get; private set; }

        public MemorySlice<T> Allocate<T>(nuint elementCount) where T : unmanaged
        {
            AllocateCallCount++;
            LastRequestedSize = elementCount * (nuint)sizeof(T);

            var slice = _inner.Allocate<T>(elementCount);
            LastAllocatedPointer = (IntPtr)slice.Pointer;

            return slice;
        }

        public void Free<T>(T* pointer) where T : unmanaged
        {
            FreeCallCount++;
            LastFreedPointer = (IntPtr)pointer;

            _inner.Free(pointer);
        }

        public MemorySlice<T> Reallocate<T>(T* pointer, nuint elementCount) where T : unmanaged
        {
            return _inner.Reallocate(pointer, elementCount);
        }
    }
}
