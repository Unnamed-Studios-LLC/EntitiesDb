using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace EntitiesDb;

/// <summary>
/// A chunk of entities, stored as rows across tight component array columns
/// </summary>
[SkipLocalsInit]
public partial struct Chunk
{
	internal Chunk(nint unmanagedComponents, Array[] managedComponents, long[] globalChangeVersions, long[] localChangeVersions, int[] idToOffsets)
	{
		UnmanagedComponents = unmanagedComponents;
		ManagedComponents = managedComponents;
		GlobalChangeVersions = globalChangeVersions;
		LocalChangeVersions = localChangeVersions;
		IdToOffsets = idToOffsets;
	}

	/// <summary>
	/// Base pointer to the unmanaged component block (component slices inside).
	/// </summary>
	internal readonly nint UnmanagedComponents { get; }

	/// <summary>
	/// One entry per managed component type (e.g., <c>T[]</c> boxed as <see cref="Array"/>).
	/// </summary>
	internal readonly Array[] ManagedComponents { get; }

	/// <summary>
	/// An array of change versions
	/// </summary>
	internal readonly long[] LocalChangeVersions { get; }

	/// <summary>
	/// An array of global change versions
	/// </summary>
	internal readonly long[] GlobalChangeVersions { get; }

	/// <summary>
	/// Id to offset mapping
	/// </summary>
	internal readonly int[] IdToOffsets { get; }

	/// <summary>
	/// The count of entities stored in this chunk
	/// </summary>
	public int EntityCount { readonly get; internal set; }

	/// <summary>
	/// Gets a reference to an <see cref="EntitiesDb.Entity"/> at a given index
	/// </summary>
	/// <param name="index">The index of the <see cref="EntitiesDb.Entity"/> to get</param>
	/// <returns>A reference to the <see cref="EntitiesDb.Entity"/> at <paramref name="index"/></returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public unsafe readonly ref readonly Entity Entity(int index)
	{
		return ref Unsafe.AsRef<Entity>((byte*)UnmanagedComponents + index * sizeof(Entity));
	}

	/// <summary>
	/// Returns a readonly reference to a component at a given index
	/// </summary>
	/// <typeparam name="T0">The component type</typeparam>
	/// <param name="index">The index to get</param>
	/// <returns>A readonly reference at <paramref name="index"/></returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly unsafe ref readonly T0? Read<T0>(int index)
	{
		var id = ComponentSingleWritable<T0>.Id;
		var offset = IdToOffsets[id];
		if (offset < 0) throw ThrowHelper.ComponentNotFound(typeof(T0));
		return ref ComponentMeta<T0>.IsUnmanaged
			? ref Unsafe.AsRef<T0?>((void*)(UnmanagedComponents + offset + index * ComponentMeta<T0>.Stride))
			: ref ((T0?[])ManagedComponents[offset])[index];
	}

	/// <summary>
	/// Returns a readonly buffer of components at a given index
	/// </summary>
	/// <typeparam name="T0">The component type</typeparam>
	/// <param name="index">The index to get</param>
	/// <returns>A readonly buffer of components at <paramref name="index"/></returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly unsafe ReadBuffer<T0> ReadBuffer<T0>(int index) where T0 : unmanaged
	{
		var id = ComponentBufferWritable<T0>.Id;
		var offset = IdToOffsets[id];
		if (offset < 0) throw ThrowHelper.ComponentNotFound(typeof(T0));
		return new ReadBuffer<T0>((void*)(UnmanagedComponents + offset + index * ComponentMeta<T0>.Stride));
	}

	/// <summary>
	/// Returns a reference to a component at a given index
	/// </summary>
	/// <typeparam name="T0">The component type</typeparam>
	/// <param name="index">The index to get</param>
	/// <returns>A reference at <paramref name="index"/></returns>
	[ChunkChange]
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly unsafe ref T0? Write<T0>(int index)
	{
		var id = ComponentSingleWritable<T0>.Id;
		var offset = IdToOffsets[id];
		if (offset < 0) throw ThrowHelper.ComponentNotFound(typeof(T0));
		if (ComponentMeta<T0>.TrackChanges) ChangeVersions.Mark(LocalChangeVersions, GlobalChangeVersions, id);
		return ref ComponentMeta<T0>.IsUnmanaged
			? ref Unsafe.AsRef<T0?>((void*)(UnmanagedComponents + offset + index * ComponentMeta<T0>.Stride))
			: ref ((T0?[])ManagedComponents[offset])[index];
	}

	/// <summary>
	/// Returns a buffer of components at a given index
	/// </summary>
	/// <typeparam name="T0">The component type</typeparam>
	/// <param name="index">The index to get</param>
	/// <returns>A buffer of components at <paramref name="index"/></returns>
	[ChunkChange]
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly unsafe WriteBuffer<T0> WriteBuffer<T0>(int index) where T0 : unmanaged
	{
		var id = ComponentBufferWritable<T0>.Id;
		var offset = IdToOffsets[id];
		if (offset < 0) throw ThrowHelper.ComponentNotFound(typeof(T0));
		if (ComponentMeta<T0>.TrackChanges) ChangeVersions.Mark(LocalChangeVersions, GlobalChangeVersions, id);
		return new WriteBuffer<T0>((void*)(UnmanagedComponents + offset + index * ComponentMeta<T0>.Stride));
	}

	/// <summary>
	/// Returns a handle to a component at the first index
	/// </summary>
	/// <typeparam name="T0">The component type</typeparam>
	/// <returns>A <see cref="EntitiesDb.WriteHandle{T}"/> to the first index</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly ReadHandle<Entity> EntityHandle()
	{
		return new ReadHandle<Entity>(ref WriteEntity(0));
	}

	/// <summary>
	/// Returns a readonly handle to a component at the first index
	/// </summary>
	/// <typeparam name="T0">The component type</typeparam>
	/// <returns>A <see cref="EntitiesDb.ReadHandle{T}"/> to the first index</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public unsafe readonly ReadHandle<T0?> ReadHandle<T0>()
	{
		var id = ComponentSingleWritable<T0>.Id;
		var offset = IdToOffsets[id];
		if (offset < 0) throw ThrowHelper.ComponentNotFound(typeof(T0));
		ref var first = ref ComponentMeta<T0>.IsUnmanaged
			? ref Unsafe.AsRef<T0?>((void*)(UnmanagedComponents + offset))
			: ref ((T0?[])ManagedComponents[offset])[0];
		return new ReadHandle<T0?>(ref first);
	}

	/// <summary>
	/// Returns a readonly handle to a buffer of components at the first index
	/// </summary>
	/// <typeparam name="T0">The component type</typeparam>
	/// <returns>A <see cref="EntitiesDb.ReadBufferHandle{T}"/> to the first index</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly unsafe ReadBufferHandle<T0> ReadBufferHandle<T0>() where T0 : unmanaged
	{
		var id = ComponentBufferWritable<T0>.Id;
		var offset = IdToOffsets[id];
		if (offset < 0) throw ThrowHelper.ComponentNotFound(typeof(T0));
		var buffer = new ReadBuffer<T0>((void*)(UnmanagedComponents + offset));
		return new ReadBufferHandle<T0>(buffer);
	}

	/// <summary>
	/// Returns a handle to a component at the first index
	/// </summary>
	/// <typeparam name="T0">The component type</typeparam>
	/// <returns>A <see cref="EntitiesDb.WriteHandle{T}"/> to the first index</returns>
	[ChunkChange]
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public unsafe readonly WriteHandle<T0?> WriteHandle<T0>()
	{
		var id = ComponentSingleWritable<T0>.Id;
		var offset = IdToOffsets[id];
		if (offset < 0) throw ThrowHelper.ComponentNotFound(typeof(T0));
		if (ComponentMeta<T0>.TrackChanges) ChangeVersions.Mark(LocalChangeVersions, GlobalChangeVersions, id);
		ref var first = ref ComponentMeta<T0>.IsUnmanaged
			? ref Unsafe.AsRef<T0?>((void*)(UnmanagedComponents + offset))
			: ref ((T0?[])ManagedComponents[offset])[0];
		return new WriteHandle<T0?>(ref first);
	}

	/// <summary>
	/// Returns a handle to a component at the first index that does <b>not</b> mark this chunk changed;
	/// call <see cref="UntrackedWriteHandle{T}.MarkChanged"/> (or <see cref="MarkChanged{T0}"/>) once
	/// something was actually written
	/// </summary>
	/// <typeparam name="T0">The component type</typeparam>
	/// <returns>A <see cref="EntitiesDb.UntrackedWriteHandle{T}"/> to the first index</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public unsafe readonly UntrackedWriteHandle<T0?> UntrackedWriteHandle<T0>()
	{
		var id = ComponentSingleWritable<T0>.Id;
		var offset = IdToOffsets[id];
		if (offset < 0) throw ThrowHelper.ComponentNotFound(typeof(T0));
		ref var first = ref ComponentMeta<T0>.IsUnmanaged
			? ref Unsafe.AsRef<T0?>((void*)(UnmanagedComponents + offset))
			: ref ((T0?[])ManagedComponents[offset])[0];
		return new UntrackedWriteHandle<T0?>(ref first, ComponentMeta<T0>.TrackChanges ? LocalChangeVersions : null, GlobalChangeVersions, id);
	}

	/// <summary>
	/// Marks this chunk changed for <typeparamref name="T0"/> (nothing for a component without [TrackChanges])
	/// </summary>
	/// <typeparam name="T0">The component type</typeparam>
	[ChunkChange]
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly void MarkChanged<T0>()
	{
		if (ComponentMeta<T0>.TrackChanges)
			MarkChanged(Component<T0>.Id);
	}

	/// <summary>
	/// Returns a handle to a buffer of components at the first index
	/// </summary>
	/// <typeparam name="T0">The component type</typeparam>
	/// <returns>A <see cref="EntitiesDb.WriteBufferHandle{T}"/> to the first index</returns>
	[ChunkChange]
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public unsafe readonly WriteBufferHandle<T0> WriteBufferHandle<T0>() where T0 : unmanaged
	{
		var id = ComponentBufferWritable<T0>.Id;
		var offset = IdToOffsets[id];
		if (offset < 0) throw ThrowHelper.ComponentNotFound(typeof(T0));
		if (ComponentMeta<T0>.TrackChanges) ChangeVersions.Mark(LocalChangeVersions, GlobalChangeVersions, id);
		var buffer = new WriteBuffer<T0>((void*)(UnmanagedComponents + offset));
		return new WriteBufferHandle<T0>(buffer);
	}

	/// <summary>
	/// Sets and replaces component value values
	/// </summary>
	/// <param name="index">The chunk index</param>
	/// <param name="t0Component"></param>
	[ChunkChange]
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly void Set<T0>(int index, in T0? t0Component)
	{
		Write<T0>(index) = t0Component;
	}

	/// <summary>
	/// Sets and replaces component value values
	/// </summary>
	/// <param name="index">The chunk index</param>
	/// <param name="t0Components"></param>
	[ChunkChange]
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly void Set<T0>(int index, ReadOnlySpan<T0> t0Components) where T0 : unmanaged
	{
		WriteBuffer<T0>(index).Set(t0Components);
	}

	/// <summary>
	/// If this chunk contains components of type <typeparamref name="T0"/>
	/// </summary>
	/// <typeparam name="T0"></typeparam>
	/// <returns></returns>
	public readonly bool Has<T0>()
	{
		var id = Component<T0>.Id;
		return IdToOffsets[id] >= 0;
	}

	/// <summary>
	/// If this chunk contains any 1 of the given components
	/// </summary>
	/// <typeparam name="T0"></typeparam>
	/// <returns></returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly bool HasAny<T0>() => Has<T0>();

	/// <summary>
	/// Returns an index enumerator
	/// </summary>
	/// <returns></returns>
	public readonly IndexEnumerator GetEnumerator()
	{
		return new IndexEnumerator(EntityCount);
	}

	/// <summary>
	/// Clears a buffer of components and releases allocated lists
	/// </summary>
	/// <param name="index">Index of the buffer to clear</param>
	/// <param name="typeId">The component type id</param>
	internal readonly unsafe void ClearBuffer<T>(int index)
	{
		var id = Component<T>.Id;
		var offset = IdToOffsets[id];
		var validCheck = offset >= 0 ? 1 : 0;
		ref var header = ref Unsafe.AsRef<BufferHeader>((void*)((UnmanagedComponents + offset + index * ComponentMeta<T>.Stride) * validCheck));
		DynamicBuffer.Clear(ref header);
	}

	/// <summary>
	/// Clears a buffer of components and releases allocated lists
	/// </summary>
	/// <param name="index">Index of the buffer to clear</param>
	/// <param name="typeId">The component type id</param>
	internal readonly unsafe void ClearBuffer(int index, int offset, int stride)
	{
		var validCheck = offset >= 0 ? 1 : 0;
		ref var header = ref Unsafe.AsRef<BufferHeader>((void*)((UnmanagedComponents + offset + index * stride) * validCheck));
		DynamicBuffer.Clear(ref header);
	}

    /// <summary>
    /// Adds an entityId at the given index
    /// </summary>
    /// <param name="index">The index to set</param>
    /// <param name="entityId">The entity id to add</param>
    internal readonly unsafe void AddEntity(int index, Entity entityId)
	{
		WriteEntity(index) = entityId;
	}

	/// <summary>
	/// Marks a type as changed
	/// </summary>
	/// <typeparam name="T0"></typeparam>
	/// <param name="id"></param>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal readonly void MarkChanged(int id)
	{
		ChangeVersions.Mark(LocalChangeVersions, GlobalChangeVersions, id);
	}

	/// <summary>
	/// Gets an <see cref="EntitiesDb.Entity"/> ref at a given index
	/// </summary>
	/// <param name="index">The index of the <see cref="EntitiesDb.Entity"/> to get</param>
	/// <returns>A <c>ref</c> of the <see cref="EntitiesDb.Entity"/> retrieved</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal readonly unsafe ref Entity WriteEntity(int index)
	{
		return ref Unsafe.AsRef<Entity>((byte*)UnmanagedComponents + index * sizeof(Entity));
	}

	/// <summary>
	/// Accepts an entity transferred from a source chunk.
	/// </summary>
	/// <param name="dstIndex">The index to transfer into</param>
	/// <param name="srcChunk">The source <see cref="Chunk"/></param>
	/// <param name="srcIndex">the index to transfer from</param>
	/// <param name="columns">The archetype's unmanaged columns that hold bytes</param>
	/// <returns>The entity id of the transferred entity</returns>
	internal readonly unsafe int AcceptEntity(
		int dstIndex, ref Chunk srcChunk, int srcIndex,
		ColumnInfo[] columns)
	{
		// get src entity
		var srcEntity = srcChunk.Entity(srcIndex);

		// copy entity id
		WriteEntity(dstIndex) = srcEntity;

		// copy unmanaged components
		var srcPtr = (byte*)srcChunk.UnmanagedComponents;
		var dstPtr = (byte*)UnmanagedComponents;
		foreach (ref readonly var column in columns.AsSpan())
		{
			ChunkMemory.Copy(
				dstPtr + column.Offset + column.Stride * dstIndex,
				srcPtr + column.Offset + column.Stride * srcIndex,
				column.Stride);
		}

		// copy managed components
		var srcManaged = srcChunk.ManagedComponents;
		var dstManaged = ManagedComponents;
		for (int i = 0; i < dstManaged.Length; i++)
		{
			var srcArray = srcManaged[i];
			Array.Copy(srcArray, srcIndex, dstManaged[i], dstIndex, 1);
			Array.Clear(srcArray, srcIndex, 1); // clear managed
		}

		return srcEntity.Id;
	}

	/// <summary>
	/// Gets a Write pointer to an unmanaged component array
	/// </summary>
	/// <param name="id"></param>
	/// <param name="offset"></param>
	/// <returns></returns>
	internal readonly nint WriteUnmanaged(int offset)
	{
		return UnmanagedComponents + offset;
	}

	/// <summary>
	/// Gets a Write array to a managed component array
	/// </summary>
	/// <param name="id"></param>
	/// <param name="offset"></param>
	/// <returns></returns>
	internal readonly Array WriteManaged(int offset)
	{
		return ManagedComponents[offset];
	}
}

