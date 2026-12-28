using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace EntitiesDb;

/// <summary>
/// An Archetype and Chunk based entity component database.
/// Stores entities with the same components in tight arrays for enumeration and cache friendliness.
/// </summary>
public sealed partial class EntityDatabase : IDisposable
{
	private readonly EntityMap _entityMap;
	private readonly long[] _globalChangeVersions = ChangeVersions.Create();
	private readonly bool _disposeParallelRunner = false;

	/// <summary>
	/// Creates a new <see cref="EntityDatabase"/> instance using default <see cref="EntityDatabaseOptions"/>
	/// (16 KB chunks, unlimited entities, parallel execution disabled).
	/// </summary>
	public EntityDatabase() : this(EntityDatabaseOptions.Default, null) { }

	/// <inheritdoc cref="EntityDatabase(EntityDatabaseOptions, IParallelJobRunner?)"/>
	public EntityDatabase(EntityDatabaseOptions options) : this(options, null) { }

	/// <summary>
	/// Creates a new <see cref="EntityDatabase"/> instance
	/// </summary>
	/// <param name="options">Options for the <see cref="EntityDatabase"/> instance</param>
	/// <param name="parallelJobRunner">The <see cref="IParallelJobRunner"/> used for parallel support, otherwise a <see cref="ParallelJobRunner"/> instance is used</param>
	/// <exception cref="ArgumentOutOfRangeException"></exception>
	public EntityDatabase(EntityDatabaseOptions options, IParallelJobRunner? parallelJobRunner = null)
	{
		if (options.ChunkByteSize <= 0) throw new ArgumentOutOfRangeException(nameof(options.ChunkByteSize), "Value cannot be less than or equal to 0");
		if (options.MaxEntities <= 0) throw new ArgumentOutOfRangeException(nameof(options.MaxEntities), "Value cannot be less than or equal to 0");

		_disposeParallelRunner = parallelJobRunner == null;
		_entityMap = new(options.MaxEntities);
		Archetypes = new(options.ChunkByteSize, _globalChangeVersions);
		MaxEntities = options.MaxEntities;
		ParallelRunner = options.ParallelThreads > 1 ? parallelJobRunner ?? new ParallelJobRunner(options.ParallelThreads) : null;
		QueryBuilder = new(Archetypes, ParallelRunner, _globalChangeVersions);
	}

	/// <summary>
	/// The amount of entities currently stored
	/// </summary>
	public int EntityCount { get; private set; }

	/// <summary>
	/// The maximum amount of entities that can be stored in the database
	/// </summary>
	public int MaxEntities { get; }

	/// <summary>
	/// All archetypes
	/// </summary>
	public ArchetypeCollection Archetypes { get; }

	/// <summary>
	/// A re-usable query builder
	/// </summary>
	public QueryBuilder QueryBuilder { get; }

	/// <summary>
	/// Enables parallel job execution. Null if ParallelThreads passed was less than or equal to 1
	/// </summary>
	public IParallelJobRunner? ParallelRunner { get; }

	/// <summary>
	/// Per component id, the latest change version handed to any chunk
	/// </summary>
	internal long[] GlobalChangeVersions => _globalChangeVersions;

	/// <summary>
	/// Adds a component to an entity. Entity components are copied to a new <see cref="Archetype"/>.
	/// </summary>
	/// <remarks>
	/// Use <see cref="Set{T0}(Entity, in T0)"/> if a component is already attached to the entity.
	/// </remarks>
	/// <param name="entityId">Id of the entity altered</param>
	/// <param name="t0Component">Component value</param>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	[StructuralChange]
	[ChunkChange]
	public void Add<T0>(Entity entity, in T0? t0Component = default)
	{
		ref var entityReference = ref GetEntity(entity);

		var srcArchetype = ArchetypeOf(in entityReference);
		var dstArchetype = Archetypes.GetAddArchetype(srcArchetype, ComponentSingle<T0>.Id, in ComponentSingle<T0>.Signature);

		// move entity to new archetype
		MoveEntity(entity.Id, ref entityReference, srcArchetype, dstArchetype);

		// set component value
		ref readonly var chunk = ref dstArchetype.GetChunk(entityReference.Slot.ChunkIndex);
		if (!ComponentMeta<T0>.IsZeroSize) chunk.Write<T0>(entityReference.Slot.Index) = t0Component;
	}

	/// <summary>
	/// Adds a component to an entity. Entity components are copied to a new <see cref="Archetype"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Use <see cref="Set{T0}(Entity, in T0)"/> if a component is already attached to the entity.
	/// </para>
	/// <para>
	/// This method does not check version equality. Prefer <see cref="Add{T0}(Entity, in T0)"/> if the entityId has potentially been recycled.
	/// </para>
	/// </remarks>
	/// <param name="entityId">Id of the entity altered</param>
	/// <param name="t0Component">Component value</param>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	[StructuralChange]
	[ChunkChange]
	public void Add<T0>(int entityId, in T0? t0Component = default)
	{
		ref var entityReference = ref GetEntity(entityId);

		var srcArchetype = ArchetypeOf(in entityReference);
		var dstArchetype = Archetypes.GetAddArchetype(srcArchetype, ComponentSingle<T0>.Id, in ComponentSingle<T0>.Signature);

		// move entity to new archetype
		MoveEntity(entityId, ref entityReference, srcArchetype, dstArchetype);

		// set component value
		ref readonly var chunk = ref dstArchetype.GetChunk(entityReference.Slot.ChunkIndex);
		if (!ComponentMeta<T0>.IsZeroSize) chunk.Write<T0>(entityReference.Slot.Index) = t0Component;
	}

	/// <summary>
	/// Adds component buffers to an entity. Entity components are copied to a new <see cref="Archetype"/>.
	/// </summary>
	/// <remarks>
	/// Use <see cref="Set{T0}(Entity, ReadOnlySpan{T0})"/> if a component buffer is already attached to the entity.
	/// </remarks>
	/// <param name="entity">The target entity</param>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	[StructuralChange]
	[ChunkChange]
	public void Add<T0>(Entity entity, T0[] t0Components) where T0 : unmanaged
	{
		Add(entity, t0Components.AsSpan());
	}

	/// <summary>
	/// Adds component buffers to an entity. Entity components are copied to a new <see cref="Archetype"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Use <see cref="Set{T0}(Entity, ReadOnlySpan{T0})"/> if a component buffer is already attached to the entity.
	/// </para>
	/// <para>
	/// This method does not check version equality. Prefer <see cref="Add{T0}(Entity, T0[])"/> if the entityId has potentially been recycled.
	/// </para>
	/// </remarks>
	/// <param name="entity">The target entity</param>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	[StructuralChange]
	[ChunkChange]
	public void Add<T0>(int entityId, T0[] t0Components) where T0 : unmanaged
	{
		Add(entityId, t0Components.AsSpan());
	}

	/// <summary>
	/// Adds component buffers to an entity. Entity components are copied to a new <see cref="Archetype"/>.
	/// </summary>
	/// <remarks>
	/// Use <see cref="Set{T0}(Entity, ReadOnlySpan{T0})"/> if a component buffer is already attached to the entity.
	/// </remarks>
	/// <param name="entity">The target entity</param>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	[StructuralChange]
	[ChunkChange]
	public void Add<T0>(Entity entity, ReadOnlySpan<T0> t0Components = default) where T0 : unmanaged
	{
		ref var entityReference = ref GetEntity(entity);

		var srcArchetype = ArchetypeOf(in entityReference);
		var dstArchetype = Archetypes.GetAddArchetype(srcArchetype, ComponentBuffer<T0>.Id, in ComponentBuffer<T0>.Signature);

		// move entity to new archetype
		MoveEntity(entity.Id, ref entityReference, srcArchetype, dstArchetype);

		// buffers must be initialized for first use since
		// SetBuffer relies on internal state
		SlotOf(in entityReference).WriteBuffer<T0>(entityReference.Slot).Set(t0Components);
	}

	/// <summary>
	/// Adds component buffers to an entity. Entity components are copied to a new <see cref="Archetype"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Use <see cref="Set{T0}(Entity, ReadOnlySpan{T0})"/> if a component buffer is already attached to the entity.
	/// </para>
	/// <para>
	/// This method does not check version equality. Prefer <see cref="Add{T0}(Entity, ReadOnlySpan{T0})"/> if the entityId has potentially been recycled.
	/// </para>
	/// </remarks>
	/// <param name="entity">The target entity</param>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	[StructuralChange]
	[ChunkChange]
	public void Add<T0>(int entityId, ReadOnlySpan<T0> t0Components = default) where T0 : unmanaged
	{
		ref var entityReference = ref GetEntity(entityId);

		var srcArchetype = ArchetypeOf(in entityReference);
		var dstArchetype = Archetypes.GetAddArchetype(srcArchetype, ComponentBuffer<T0>.Id, in ComponentBuffer<T0>.Signature);

		// move entity to new archetype
		MoveEntity(entityId, ref entityReference, srcArchetype, dstArchetype);

		// buffers must be initialized for first use since
		// SetBuffer relies on internal state
		SlotOf(in entityReference).WriteBuffer<T0>(entityReference.Slot).Set(t0Components);
    }

    /// <summary>
    /// Adds components to an entity while removing others. Entity components are copied to a new <see cref="Archetype"/>.
    /// </summary>
    /// <param name="entity">The target entity</param>
    /// <param name="t0Component">Component value</param>
    /// <exception cref="EntityException"></exception>
    /// <exception cref="ComponentException"></exception>
    [StructuralChange]
    [ChunkChange]
    public void AddAndRemove<T0>(Entity entity, in T0? t0Component, in Signature removedSignature)
    {
        var addedSignature = ComponentSingle<T0>.Signature;
        ref var entityReference = ref GetEntity(entity);

        var srcArchetype = ArchetypeOf(in entityReference);
        var dstSignature = srcArchetype.Signature.AndNot(in removedSignature).Or(in addedSignature);
        var dstArchetype = Archetypes.GetOrCreateArchetype(dstSignature);

        // move entity to new archetype
        MoveEntity(entity.Id, ref entityReference, srcArchetype, dstArchetype);

        // set component value
        ref readonly var chunk = ref dstArchetype.GetChunk(entityReference.Slot.ChunkIndex);
        if (!ComponentMeta<T0>.IsZeroSize) chunk.Write<T0>(entityReference.Slot.Index) = t0Component;
    }

	/// <summary>
	/// Adds components to an entity while removing others. Entity components are copied to a new <see cref="Archetype"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This method does not check version equality. Prefer <see cref="AddAndRemove{T0}(Entity, in T0, in Signature)"/> if the entityId has potentially been recycled.
	/// </para>
	/// </remarks>
	/// <param name="entityId">The target entity id</param>
	/// <param name="t0Component">Component value</param>
	/// <param name="removedSignature">The signature of components to remove. Use <see cref="Component{T}"/> for quick generation.</param>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	[StructuralChange]
    [ChunkChange]
    public void AddAndRemove<T0>(int entityId, in T0? t0Component, in Signature removedSignature)
    {
        var addedSignature = ComponentSingle<T0>.Signature;
        ref var entityReference = ref GetEntity(entityId);

        var srcArchetype = ArchetypeOf(in entityReference);
        var dstSignature = srcArchetype.Signature.AndNot(in removedSignature).Or(in addedSignature);
        var dstArchetype = Archetypes.GetOrCreateArchetype(dstSignature);

        // move entity to new archetype
        MoveEntity(entityId, ref entityReference, srcArchetype, dstArchetype);

        // set component value
        ref readonly var chunk = ref dstArchetype.GetChunk(entityReference.Slot.ChunkIndex);
        if (!ComponentMeta<T0>.IsZeroSize) chunk.Write<T0>(entityReference.Slot.Index) = t0Component;
    }

    /// <summary>
    /// Adds component buffers to an entity while removing others. Entity components are copied to a new <see cref="Archetype"/>.
    /// </summary>
    /// <param name="entity">The target entity</param>
	/// <param name="removedSignature">The signature of components to remove. Use <see cref="Component{T}"/> for quick generation.</param>
    /// <exception cref="EntityException"></exception>
    /// <exception cref="ComponentException"></exception>
    [StructuralChange]
    [ChunkChange]
    public void AddAndRemove<T0>(Entity entity, T0[] t0Components, in Signature removedSignature) where T0 : unmanaged
    {
        AddAndRemove(entity, t0Components.AsSpan(), in removedSignature);
    }

    /// <summary>
    /// Adds component buffers to an entity while removing others. Entity components are copied to a new <see cref="Archetype"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This method does not check version equality. Prefer <see cref="AddAndRemove{T0}(Entity, T0[], in Signature)"/> if the entityId has potentially been recycled.
    /// </para>
    /// </remarks>
    /// <param name="entityId">The target entity</param>
	/// <param name="removedSignature">The signature of components to remove. Use <see cref="Component{T}"/> for quick generation.</param>
    /// <exception cref="EntityException"></exception>
    /// <exception cref="ComponentException"></exception>
    [StructuralChange]
    [ChunkChange]
    public void AddAndRemove<T0>(int entityId, T0[] t0Components, in Signature removedSignature) where T0 : unmanaged
    {
        AddAndRemove(entityId, t0Components.AsSpan(), in removedSignature);
    }

    /// <summary>
    /// Adds component buffers to an entity while removing others. Entity components are copied to a new <see cref="Archetype"/>.
    /// </summary>
    /// <param name="entity">The target entity</param>
	/// <param name="removedSignature">The signature of components to remove. Use <see cref="Component{T}"/> for quick generation.</param>
    /// <exception cref="EntityException"></exception>
    /// <exception cref="ComponentException"></exception>
    [StructuralChange]
    [ChunkChange]
    public void AddAndRemove<T0>(Entity entity, ReadOnlySpan<T0> t0Components, in Signature removedSignature) where T0 : unmanaged
    {
        var addedSignature = ComponentBuffer<T0>.Signature;
        ref var entityReference = ref GetEntity(entity);

        var srcArchetype = ArchetypeOf(in entityReference);
        var dstSignature = srcArchetype.Signature.AndNot(in removedSignature).Or(in addedSignature);
        var dstArchetype = Archetypes.GetOrCreateArchetype(dstSignature);

        // move entity to new archetype
        MoveEntity(entity.Id, ref entityReference, srcArchetype, dstArchetype);

        // buffers must be initialized for first use since
        // SetBuffer relies on internal state
        SlotOf(in entityReference).WriteBuffer<T0>(entityReference.Slot).Set(t0Components);
    }

    /// <summary>
    /// Adds component buffers to an entity while removing others. Entity components are copied to a new <see cref="Archetype"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This method does not check version equality. Prefer <see cref="AddAndRemove{T0}(Entity, ReadOnlySpan{T0}, in Signature)"/> if the entityId has potentially been recycled.
    /// </para>
    /// </remarks>
    /// <param name="entityId">The target entity</param>
	/// <param name="removedSignature">The signature of components to remove. Use <see cref="Component{T}"/> for quick generation.</param>
    /// <exception cref="EntityException"></exception>
    /// <exception cref="ComponentException"></exception>
    [StructuralChange]
    [ChunkChange]
    public void AddAndRemove<T0>(int entityId, ReadOnlySpan<T0> t0Components, in Signature removedSignature) where T0 : unmanaged
    {
        var addedSignature = ComponentBuffer<T0>.Signature;
        ref var entityReference = ref GetEntity(entityId);

        var srcArchetype = ArchetypeOf(in entityReference);
        var dstSignature = srcArchetype.Signature.AndNot(in removedSignature).Or(in addedSignature);
        var dstArchetype = Archetypes.GetOrCreateArchetype(dstSignature);

        // move entity to new archetype
        MoveEntity(entityId, ref entityReference, srcArchetype, dstArchetype);

        // buffers must be initialized for first use since
        // SetBuffer relies on internal state
        SlotOf(in entityReference).WriteBuffer<T0>(entityReference.Slot).Set(t0Components);
    }

    /// <summary>
    /// Clears all data, destroys all entities and resets versions.
    /// </summary>
	/// <remarks>
	/// Call <see cref="TrimExcess(bool)"/> to return memory.
	/// </remarks>
    public void Clear()
    {
		Archetypes.Clear();
		_entityMap.Clear(); // also forgets freed ids: they pointed past the reset map
		EntityCount = 0;
    }

    /// <summary>
    /// Clones an existing entity and its components
    /// </summary>
    /// <param name="entity">The target entity</param>
    /// <returns>Id of the cloned entity</returns>
    /// <exception cref="EntityException"></exception>
    /// <exception cref="MaxReachedException"></exception>
    [StructuralChange]
	[ChunkChange]
	public Entity Clone(Entity entity)
	{
		ref var srcReference = ref GetEntity(entity);
		return CloneEntity(ArchetypeOf(in srcReference), srcReference.Slot);
	}

	/// <summary>
	/// Clones an existing entity and its components
	/// </summary>
	/// <remarks>
	/// This method does not check version equality. Prefer <see cref="Clone(Entity)"/> if the entityId has potentially been recycled.
	/// </remarks>
	/// <param name="entity">The target entity</param>
	/// <returns>Id of the cloned entity</returns>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="MaxReachedException"></exception>
	[StructuralChange]
	[ChunkChange]
	public Entity Clone(int entityId)
	{
		ref var srcReference = ref GetEntity(entityId);
		return CloneEntity(ArchetypeOf(in srcReference), srcReference.Slot);
	}

	/// <summary>
	/// Creates an empty entity
	/// </summary>
	/// <returns>Id of the created entity</returns>
	/// <exception cref="MaxReachedException"></exception>
	[StructuralChange]
	[ChunkChange]
	public Entity Create()
	{
		CreateEntity(Archetypes.GetOrCreateArchetype(Signature.Empty), out var entity, out _);
		return entity;
    }

    /// <summary>
    /// Creates an entity with components defined in the given signature. All component values are defaulted
    /// </summary>
    /// <returns>Id of the created entity</returns>
    /// <exception cref="MaxReachedException"></exception>
    [StructuralChange]
    [ChunkChange]
    public Entity Create(in Signature signature)
    {
		var archetype = Archetypes.GetOrCreateArchetype(in signature);
		ref var chunk = ref CreateEntity(archetype, out var entity, out var index);
		archetype.InitEntity(ref chunk, index);
		return entity;
    }

    /// <summary>
    /// Creates an entity with components
    /// </summary>
    /// <returns>Id of the created entity</returns>
    /// <exception cref="MaxReachedException"></exception>
    [StructuralChange]
	[ChunkChange]
	public Entity Create<T0>(in T0? t0Component = default)
	{
		ref var chunk = ref CreateEntity(Archetypes.GetOrCreateArchetype(in ComponentSingle<T0>.Signature), out var entity, out var index);
		if (!ComponentMeta<T0>.IsZeroSize) chunk.Write<T0>(index) = t0Component;
		return entity;
	}

	/// <summary>
	/// Creates an entity with a buffer of components
	/// </summary>
	/// <returns>Id of the created entity</returns>
	/// <exception cref="MaxReachedException"></exception>
	[StructuralChange]
	[ChunkChange]
	public Entity Create<T0>(T0[] t0Components) where T0 : unmanaged
	{
		return Create(t0Components.AsSpan());
	}

	/// <summary>
	/// Creates an entity with a buffer of components
	/// </summary>
	/// <returns>Id of the created entity</returns>
	/// <exception cref="MaxReachedException"></exception>
	[StructuralChange]
	[ChunkChange]
	public Entity Create<T0>(ReadOnlySpan<T0> t0Components = default) where T0 : unmanaged
	{
		ref var chunk = ref CreateEntity(Archetypes.GetOrCreateArchetype(in ComponentBuffer<T0>.Signature), out var entity, out var index);
		chunk.WriteBuffer<T0>(index).Init(t0Components);
		return entity;
	}

	/// <summary>
	/// Destroys a given entity
	/// </summary>
	/// <param name="entity">The target entity</param>
	/// <exception cref="EntityException"></exception>
	[StructuralChange]
	public void Destroy(Entity entity)
	{
		ref var entityReference = ref GetEntity(entity);
		DestroyEntity(entity.Id, ref entityReference);
    }

    /// <summary>
    /// Destroys a given entity
    /// </summary>
	/// <remarks>
	/// This method does not check version equality. Prefer <see cref="Destroy(Entity)"/> if the entityId has potentially been recycled.
	/// </remarks>
    /// <param name="entity">The target entity</param>
    /// <exception cref="EntityException"></exception>
    [StructuralChange]
    public void Destroy(int entityId)
    {
        ref var entityReference = ref GetEntity(entityId);
		DestroyEntity(entityId, ref entityReference);
    }

    /// <summary>
    /// Returns if an entity exists at a given id
    /// </summary>
    /// <param name="entity">Entity to check</param>
    /// <returns>If an entity exists at the given id &amp; the <see cref="Entity.Version"/> is the same.</returns>
    public bool Exists(Entity entity)
	{
		ref var entityReference = ref _entityMap.TryGetReference(entity.Id, out var foundEntity);
		return foundEntity &&
			entityReference.Version == entity.Version;
    }

    /// <summary>
    /// Returns if an entity exists at a given id
    /// </summary>
	/// <remarks>
	/// This method does not check version equality. Prefer <see cref="Exists(Entity)"/> if the entityId has potentially been recycled.
	/// </remarks>
    /// <param name="entity">Entity to check</param>
    /// <returns>If an entity exists at the given id &amp; the <see cref="Entity.Version"/> is the same.</returns>
    public bool Exists(int entityId)
    {
        _entityMap.TryGetReference(entityId, out var foundEntity);
        return foundEntity;
    }

    /// <summary>
    /// Moves an entity to a new signature
    /// </summary>
    /// <param name="entity">The target entity</param>
    /// <exception cref="EntityException"></exception>
    [ChunkChange]
    [StructuralChange]
    public void Move(Entity entity, in Signature signature)
    {
        // get entity
        ref var entityReference = ref GetEntity(entity.Id);
        var srcArchetype = ArchetypeOf(in entityReference);
        var dstArchetype = Archetypes.GetOrCreateArchetype(signature);

        // move entity to new archetype
        MoveEntity(entity.Id, ref entityReference, srcArchetype, dstArchetype);
    }

    /// <summary>
    /// Moves an entity to a new signature
    /// </summary>
	/// <remarks>
	/// This method does not check version equality. Prefer <see cref="Move(Entity, in Signature)"/> if the entityId has potentially been recycled.
	/// </remarks>
    /// <param name="entityId">The target entity</param>
    /// <exception cref="EntityException"></exception>
    [ChunkChange]
    [StructuralChange]
    public void Move(int entityId, in Signature signature)
    {
        // get entity
        ref var entityReference = ref GetEntity(entityId);
        var srcArchetype = ArchetypeOf(in entityReference);
        var dstArchetype = Archetypes.GetOrCreateArchetype(signature);

        // move entity to new archetype
        MoveEntity(entityId, ref entityReference, srcArchetype, dstArchetype);
    }

    /// <summary>
    /// Returns a readonly reference to a component for an entity.
    /// Ref values may be invalid after structural changes and should not be stored.
    /// </summary>
    /// <typeparam name="T0">Component type</typeparam>
    /// <param name="entity">The target entity</param>
    /// <returns>Reference to the component for the given entity</returns>
    /// <exception cref="EntityException"></exception>
    /// <exception cref="ComponentException"></exception>
    public ref readonly T0? Read<T0>(Entity entity)
	{
		ref var entityReference = ref GetEntity(entity);
		return ref SlotOf(in entityReference).Read<T0>(entityReference.Slot);
	}

	/// <summary>
	/// Returns a readonly reference to a component for an entity.
	/// Ref values may be invalid after structural changes and should not be stored.
	/// </summary>
	/// <remarks>
	/// This method does not check version equality. Prefer <see cref="Read{T0}(Entity)"/> if the entityId has potentially been recycled.
	/// </remarks>
	/// <typeparam name="T0">Component type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <returns>Reference to the component for the given entity</returns>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	public ref readonly T0? Read<T0>(int entityId)
	{
		ref var entityReference = ref GetEntity(entityId);
		return ref SlotOf(in entityReference).Read<T0>(entityReference.Slot);
	}

	/// <summary>
	/// Returns a readonly component buffer for an entity.
	/// Buffer is invalid after structural changes and should not be stored.
	/// </summary>
	/// <typeparam name="T0">Component type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <returns>Component buffer for the given entity</returns>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	public ReadBuffer<T0> ReadBuffer<T0>(Entity entity) where T0 : unmanaged
	{
		ref var entityReference = ref GetEntity(entity);
		return SlotOf(in entityReference).ReadBuffer<T0>(entityReference.Slot);
	}

	/// <summary>
	/// Returns a readonly component buffer for an entity.
	/// Buffer is invalid after structural changes and should not be stored.
	/// </summary>
	/// <remarks>
	/// This method does not check version equality. Prefer <see cref="ReadBuffer{T0}(Entity)"/> if the entityId has potentially been recycled.
	/// </remarks>
	/// <typeparam name="T0">Component type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <returns>Component buffer for the given entity</returns>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	public ReadBuffer<T0> ReadBuffer<T0>(int entityId) where T0 : unmanaged
	{
		ref var entityReference = ref GetEntity(entityId);
		return SlotOf(in entityReference).ReadBuffer<T0>(entityReference.Slot);
    }

    /// <summary>
    /// <para>
	/// Attempts to read a component for an entity. Will return false if the entity does not have the component.
	/// </para>
	/// <para>
	/// This method will still throw if the entity does not exist.
	/// </para>
    /// </summary>
    /// <typeparam name="T0">Component type</typeparam>
    /// <param name="entity">The target entity</param>
    /// <returns>Reference to the component for the given entity</returns>
    /// <exception cref="EntityException"></exception>
    public bool TryRead<T0>(Entity entity, out T0? component)
    {
        ref var entityReference = ref GetEntity(entity);
        return SlotOf(in entityReference).TryRead(entityReference.Slot, out component);
    }

    /// <summary>
    /// <para>
	/// Attempts to read a component for an entity. Will return false if the entity does not have the component.
	/// </para>
	/// <para>
	/// This method will still throw if the entity does not exist.
	/// </para>
    /// </summary>
    /// <remarks>
    /// This method does not check version equality. Prefer <see cref="TryRead{T0}(Entity, out T0)"/> if the entityId has potentially been recycled.
    /// </remarks>
    /// <typeparam name="T0">Component type</typeparam>
    /// <param name="entity">The target entity</param>
    /// <returns>Reference to the component for the given entity</returns>
    /// <exception cref="EntityException"></exception>
    public bool TryRead<T0>(int entityId, out T0? component)
    {
        ref var entityReference = ref GetEntity(entityId);
        return SlotOf(in entityReference).TryRead(entityReference.Slot, out component);
    }

    /// <summary>
    /// <para>
    /// Attempts to read a buffer of components for an entity. Will return false if the entity does not have the component.
	/// </para>
	/// <para>
	/// Buffer is invalid after structural changes and should not be stored.
	/// </para>
	/// <para>
	/// This method will still throw if the entity does not exist.
	/// </para>
    /// </summary>
    /// <typeparam name="T0">Component type</typeparam>
    /// <param name="entity">The target entity</param>
    /// <returns>Component buffer for the given entity</returns>
    /// <exception cref="EntityException"></exception>
    public bool TryReadBuffer<T0>(Entity entity, out ReadBuffer<T0> buffer) where T0 : unmanaged
    {
        ref var entityReference = ref GetEntity(entity);
        if (!SlotOf(in entityReference).Has<T0>())
        {
            buffer = default;
            return false;
        }

        buffer = SlotOf(in entityReference).ReadBuffer<T0>(entityReference.Slot);
        return true;
    }

    /// <summary>
    /// <para>
    /// Attempts to read a buffer of components for an entity. Will return false if the entity does not have the component.
	/// </para>
	/// <para>
	/// Buffer is invalid after structural changes and should not be stored.
	/// </para>
	/// <para>
	/// This method will still throw if the entity does not exist.
	/// </para>
    /// </summary>
    /// <remarks>
    /// This method does not check version equality. Prefer <see cref="TryReadBuffer{T0}(Entity, out EntitiesDb.ReadBuffer{T0})"/> if the entityId has potentially been recycled.
    /// </remarks>
    /// <typeparam name="T0">Component type</typeparam>
    /// <param name="entity">The target entity</param>
    /// <returns>Component buffer for the given entity</returns>
    /// <exception cref="EntityException"></exception>
    public bool TryReadBuffer<T0>(int entityId, out ReadBuffer<T0> buffer) where T0 : unmanaged
    {
        ref var entityReference = ref GetEntity(entityId);
        if (!SlotOf(in entityReference).Has<T0>())
        {
            buffer = default;
            return false;
        }

        buffer = SlotOf(in entityReference).ReadBuffer<T0>(entityReference.Slot);
        return true;
    }

    /// <summary>
    /// Returns a reference to a component for an entity.
    /// Ref values may be invalid after structural changes and should not be stored.
    /// </summary>
    /// <remarks>
    /// Marks the accessed <see cref="Chunk"/> as changed.
    /// </remarks>
    /// <typeparam name="T0">Component type</typeparam>
    /// <param name="entity">The target entity</param>
    /// <returns>Reference to the component for the given entity</returns>
    /// <exception cref="EntityException"></exception>
    /// <exception cref="ComponentException"></exception>
    [ChunkChange]
	public ref T0? Write<T0>(Entity entity)
	{
		ref var entityReference = ref GetEntity(entity);
		return ref SlotOf(in entityReference).Write<T0>(entityReference.Slot);
	}

	/// <summary>
	/// Returns a reference to a component for an entity.
	/// Ref values may be invalid after structural changes and should not be stored.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Marks the accessed <see cref="Chunk"/> as changed.
	/// </para>
	/// <para>
	/// This method does not check version equality. Prefer <see cref="Write{T0}(Entity)"/> if the entityId has potentially been recycled.
	/// </para>
	/// </remarks>
	/// <typeparam name="T0">Component type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <returns>Reference to the component for the given entity</returns>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	[ChunkChange]
	public ref T0? Write<T0>(int entityId)
	{
		ref var entityReference = ref GetEntity(entityId);
		return ref SlotOf(in entityReference).Write<T0>(entityReference.Slot);
	}

	/// <summary>
	/// Returns a component buffer for an entity.
	/// Buffer is invalid after structural changes and should not be stored.
	/// </summary>
	/// <remarks>
	/// Marks the accessed <see cref="Chunk"/> as changed.
	/// </remarks>
	/// <typeparam name="T0">Component type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <returns>Component buffer for the given entity</returns>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	[ChunkChange]
	public WriteBuffer<T0> WriteBuffer<T0>(Entity entity) where T0 : unmanaged
	{
		ref var entityReference = ref GetEntity(entity);
		return SlotOf(in entityReference).WriteBuffer<T0>(entityReference.Slot);
	}

	/// <summary>
	/// Returns a component buffer for an entity.
	/// Buffer is invalid after structural changes and should not be stored.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Marks the accessed <see cref="Chunk"/> as changed.
	/// </para>
	/// <para>
	/// This method does not check version equality. Prefer <see cref="WriteBuffer{T0}(Entity)"/> if the entityId has potentially been recycled.
	/// </para>
	/// </remarks>
	/// <typeparam name="T0">Component type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <returns>Component buffer for the given entity</returns>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	[ChunkChange]
	public WriteBuffer<T0> WriteBuffer<T0>(int entityId) where T0 : unmanaged
	{
		ref var entityReference = ref GetEntity(entityId);
		return SlotOf(in entityReference).WriteBuffer<T0>(entityReference.Slot);
	}

	/// <summary>
	/// Returns if an entity has given component types
	/// </summary>
	/// <typeparam name="T">Component type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <returns>If the entity has the given component type</returns>
	/// <exception cref="EntityException"></exception>
	public bool Has<T0>(Entity entity)
	{
		ref var reference = ref GetEntity(entity);
		return SlotOf(in reference).Has<T0>();
	}

	/// <summary>
	/// Returns if an entity has given component types
	/// </summary>
	/// <remarks>
	/// This method does not check version equality. Prefer <see cref="Has{T0}(Entity)"/> if the entityId has potentially been recycled.
	/// </remarks>
	/// <typeparam name="T">Component type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <returns>If the entity has the given component type</returns>
	/// <exception cref="EntityException"></exception>
	public bool Has<T0>(int entityId)
	{
		ref var reference = ref GetEntity(entityId);
		return SlotOf(in reference).Has<T0>();
    }

    /// <summary>
    /// Returns if an entity has any 1 of the given component types
    /// </summary>
    /// <typeparam name="T">Component type</typeparam>
    /// <param name="entity">The target entity</param>
    /// <returns>If the entity has the given component type</returns>
    /// <exception cref="EntityException"></exception>
    public bool HasAny<T0>(Entity entity)
    {
        ref var reference = ref GetEntity(entity);
        return SlotOf(in reference).Has<T0>();
    }

    /// <summary>
    /// Returns if an entity has any 1 of the given component types
    /// </summary>
    /// <remarks>
    /// This method does not check version equality. Prefer <see cref="HasAny{T0}(Entity)"/> if the entityId has potentially been recycled.
    /// </remarks>
    /// <typeparam name="T">Component type</typeparam>
    /// <param name="entity">The target entity</param>
    /// <returns>If the entity has any 1 of the given component types</returns>
    /// <exception cref="EntityException"></exception>
    public bool HasAny<T0>(int entityId)
    {
        ref var reference = ref GetEntity(entityId);
        return SlotOf(in reference).Has<T0>();
    }

    /// <summary>
    /// Removes components from a given entity
    /// </summary>
    /// <typeparam name="T0">Component type</typeparam>
    /// <param name="entity">The target entity</param>
    /// <returns>If the component was found and removed</returns>
    /// <exception cref="EntityException"></exception>
    /// <exception cref="ComponentException"></exception>
    [StructuralChange]
	public void Remove<T0>(Entity entity)
	{
		ref var entityReference = ref GetEntity(entity);

		var srcArchetype = ArchetypeOf(in entityReference);
		var dstArchetype = Archetypes.GetRemoveArchetype(srcArchetype, Component<T0>.Id, in Component<T0>.Signature);

		// move entity to new archetype
		MoveEntity(entity.Id, ref entityReference, srcArchetype, dstArchetype);
	}

	/// <summary>
	/// Removes components from a given entity
	/// </summary>
	/// <remarks>
	/// This method does not check version equality. Prefer <see cref="Remove{T0}(Entity)"/> if the entityId has potentially been recycled.
	/// </remarks>
	/// <typeparam name="T0">Component type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <returns>If the component was found and removed</returns>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	[StructuralChange]
	public void Remove<T0>(int entityId)
	{
		ref var entityReference = ref GetEntity(entityId);

		var srcArchetype = ArchetypeOf(in entityReference);
		var dstArchetype = Archetypes.GetRemoveArchetype(srcArchetype, Component<T0>.Id, in Component<T0>.Signature);

		// move entity to new archetype
		MoveEntity(entityId, ref entityReference, srcArchetype, dstArchetype);
    }

    /// <summary>
    /// Removes components from a given entity
    /// </summary>
    /// <param name="entity">The target entity</param>
	/// <param name="removedSignature">Signature of components to remove. Use <see cref="Component{T}"/> to generate.</param>
    /// <returns>If the component was found and removed</returns>
    /// <exception cref="EntityException"></exception>
    /// <exception cref="ComponentException"></exception>
    [StructuralChange]
    public void Remove(Entity entity, in Signature removedSignature)
    {
        ref var entityReference = ref GetEntity(entity);

        var srcArchetype = ArchetypeOf(in entityReference);
        var dstSignature = srcArchetype.Signature.AndNot(in removedSignature);
        var dstArchetype = Archetypes.GetOrCreateArchetype(in dstSignature);

        // move entity to new archetype
        MoveEntity(entity.Id, ref entityReference, srcArchetype, dstArchetype);
    }

	/// <summary>
	/// Removes components from a given entity
	/// </summary>
	/// <remarks>
	/// This method does not check version equality. Prefer <see cref="Remove{T0}(Entity)"/> if the entityId has potentially been recycled.
	/// </remarks>
	/// <param name="entityId">The target entity</param>
	/// <param name="removedSignature">Signature of components to remove. Use <see cref="Component{T}"/> to generate.</param>
	/// <returns>If the component was found and removed</returns>
	/// <exception cref="EntityException"></exception>
	/// <exception cref="ComponentException"></exception>
	[StructuralChange]
    public void Remove(int entityId, in Signature removedSignature)
    {
        ref var entityReference = ref GetEntity(entityId);

        var srcArchetype = ArchetypeOf(in entityReference);
        var dstSignature = srcArchetype.Signature.AndNot(in removedSignature);
        var dstArchetype = Archetypes.GetOrCreateArchetype(in dstSignature);

        // move entity to new archetype
        MoveEntity(entityId, ref entityReference, srcArchetype, dstArchetype);
    }

    /// <summary>
    /// Reserves space for a given amounts of entities in a matching <see cref="Archetype"/>
    /// </summary>
    /// <typeparam name="T0"></typeparam>
    /// <param name="entityCount">The amount of entity space to reserve</param>
    [StructuralChange]
	public void Reserve<T0>(int entityCount)
	{
		_entityMap.EnsureCapacity(EntityCount + entityCount - _entityMap.FreeCount);
		var signature = Signature.From<T0>();
		var archetype = Archetypes.GetOrCreateArchetype(in signature);
		archetype.Reserve(entityCount);
	}

    /// <summary>
    /// Gets the archetype of a given entity
    /// </summary>
    /// <param name="entity">The target entity</param>
    /// <returns>The entity's archetype</returns>
    /// <exception cref="EntityException"></exception>
    public Archetype GetArchetype(Entity entity)
	{
		ref var entityReference = ref GetEntity(entity);
		return ArchetypeOf(in entityReference);
	}

    /// <summary>
    /// Gets the archetype of a given entity
    /// </summary>
    /// <remarks>
    /// This method does not check version equality. Prefer <see cref="GetArchetype(Entity)"/> if the entityId has potentially been recycled.
    /// </remarks>
    /// <param name="entity">The target entity</param>
    /// <returns>The entity's archetype</returns>
    /// <exception cref="EntityException"></exception>
    public Archetype GetArchetype(int entityId)
	{
		ref var entityReference = ref GetEntity(entityId);
		return ArchetypeOf(in entityReference);
	}

	/// <summary>
	/// Gets the archetype of a given <see cref="Signature"/>
	/// </summary>
	/// <param name="entity">The target <see cref="Signature"/></param>
	/// <returns></returns>
	public Archetype GetArchetype(in Signature signature)
	{
		return Archetypes.GetOrCreateArchetype(in signature);
    }

    /// <summary>
    /// Gets the signature of a given entity
    /// </summary>
    /// <param name="entity">The target entity</param>
    /// <returns>The entity's signature</returns>
	/// <exception cref="EntityException"></exception>
    public Signature GetSignature(Entity entity)
    {
        ref var entityReference = ref GetEntity(entity);
        return ArchetypeOf(in entityReference).Signature;
    }

    /// <summary>
    /// Gets the signature of a given entity
    /// </summary>
    /// <param name="entityId">The target entity</param>
    /// <returns>The entity's signature</returns>
	/// <exception cref="EntityException"></exception>
    public Signature GetSignature(int entityId)
    {
        ref var entityReference = ref GetEntity(entityId);
        return ArchetypeOf(in entityReference).Signature;
    }

    /// <summary>
    /// Gets <see cref="EntityData"/> for faster read/write of multiple components. Avoid's duplicate entity slot lookups.
    /// </summary>
    /// <remarks>
    /// The data is invalid after any structural change and should not be stored.
    /// </remarks>
    /// <param name="entity"></param>
    /// <returns>An <see cref="EntityData"/> for the given entity.</returns>
    public EntityData GetEntityData(Entity entity)
	{
		ref var reference = ref GetEntity(entity);
		ref var chunk = ref ArchetypeOf(in reference).GetChunk(reference.Slot.ChunkIndex);
		return new EntityData(ref chunk, reference.Slot.Index);
    }

    /// <summary>
    /// Gets <see cref="EntityData"/> for faster read/write of multiple components. Avoid's duplicate entity slot lookups.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The data is invalid after any structural change and should not be stored.
    /// </para>
    /// <para>
    /// This method does not check version equality. Prefer <see cref="GetEntityData(Entity)"/> if the entityId has potentially been recycled.
    /// </para>
    /// </remarks>
    /// <param name="entity"></param>
    /// <returns>An <see cref="EntityData"/> for the given entity.</returns>
    public EntityData GetEntityData(int entityId)
	{
		ref var reference = ref GetEntity(entityId);
		ref var chunk = ref ArchetypeOf(in reference).GetChunk(reference.Slot.ChunkIndex);
		return new EntityData(ref chunk, reference.Slot.Index);
    }

    /// <summary>
    /// Tries to get <see cref="EntityData"/> for faster read/write of multiple components. Avoid's duplicate entity slot lookups.
    /// </summary>
    /// <remarks>
    /// The data is invalid after any structural change and should not be stored.
    /// </remarks>
    /// <param name="entity"></param>
    /// <returns>If an <see cref="EntityData"/> was found for the given entity.</returns>
    public bool TryGetEntityData(Entity entity, out EntityData data)
    {
        ref var reference = ref _entityMap.TryGetReference(entity.Id, out var foundEntity);
		if (!foundEntity || entity.Version != reference.Version)
		{
			data = default;
            return false;
        }

        ref var chunk = ref ArchetypeOf(in reference).GetChunk(reference.Slot.ChunkIndex);
        data = new EntityData(ref chunk, reference.Slot.Index);
		return true;
    }

    /// <summary>
    /// Tries to get <see cref="EntityData"/> for faster read/write of multiple components. Avoid's duplicate entity slot lookups.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The data is invalid after any structural change and should not be stored.
    /// </para>
    /// <para>
    /// This method does not check version equality. Prefer <see cref="TryGetEntityData(Entity, out EntityData)"/> if the entityId has potentially been recycled.
    /// </para>
    /// </remarks>
    /// <param name="entityId"></param>
    /// <returns>If an <see cref="EntityData"/> was found for the given entity.</returns>
    public bool TryGetEntityData(int entityId, out EntityData data)
    {
        ref var reference = ref _entityMap.TryGetReference(entityId, out var foundEntity);
        if (!foundEntity)
        {
            data = default;
            return false;
        }

        ref var chunk = ref ArchetypeOf(in reference).GetChunk(reference.Slot.ChunkIndex);
        data = new EntityData(ref chunk, reference.Slot.Index);
        return true;
    }

    /// <summary>
    /// Sets component values for a given entity
    /// </summary>
    /// <typeparam name="T">The component type</typeparam>
    /// <param name="entity">The target entity</param>
    /// <param name="t0Component">The value to set</param>
    [ChunkChange]
	public void Set<T0>(Entity entity, in T0? t0Component)
	{
        ref var entityReference = ref GetEntity(entity);
		SlotOf(in entityReference).Write<T0>(entityReference.Slot) = t0Component;
	}

	/// <summary>
	/// Sets component values for a given entity
	/// </summary>
	/// <remarks>
	/// This method does not check version equality. Prefer <see cref="Set{T0}(Entity, in T0)"/> if the entityId has potentially been recycled.
	/// </remarks>
	/// <typeparam name="T">The component type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <param name="t0Component">The value to set</param>
	[ChunkChange]
	public void Set<T0>(int entityId, in T0? t0Component)
	{
		ref var entityReference = ref GetEntity(entityId);
		SlotOf(in entityReference).Write<T0>(entityReference.Slot) = t0Component;
	}

	/// <summary>
	/// Sets buffer values for a given entity
	/// </summary>
	/// <remarks>
	/// This method will overwrite any existing buffer values.
	/// Use <see cref="WriteBuffer{T0}(Entity)"/> and <see cref="WriteBuffer{T}.AddRange(ReadOnlySpan{T})"/> to append values.
	/// </remarks>
	/// <typeparam name="T0">The buffer type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <param name="t0Components">The values to set</param>
	[ChunkChange]
	public void Set<T0>(Entity entity, T0[] t0Components) where T0 : unmanaged
	{
		Set(entity, t0Components.AsSpan());
	}

	/// <summary>
	/// Sets buffer values for a given entity
	/// </summary>
	/// <remarks>
	/// <para>
	/// This method will overwrite any existing buffer values.
	/// Use <see cref="WriteBuffer{T0}(Entity)"/> and <see cref="WriteBuffer{T}.AddRange(ReadOnlySpan{T})"/> to append values.
	/// </para>
	/// <para>
	/// This method does not check version equality. Prefer <see cref="Set{T0}(Entity, T0[])"/> if the entityId has potentially been recycled.
	/// </para>
	/// </remarks>
	/// <typeparam name="T0">The buffer type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <param name="t0Components">The values to set</param>
	[ChunkChange]
	public void Set<T0>(int entityId, T0[] t0Components) where T0 : unmanaged
	{
		Set(entityId, t0Components.AsSpan());
	}

	/// <summary>
	/// Sets buffer values for a given entity
	/// </summary>
	/// <remarks>
	/// <para>
	/// This method will overwrite any existing buffer values.
	/// Use <see cref="WriteBuffer{T0}(Entity)"/> and <see cref="WriteBuffer{T}.AddRange(ReadOnlySpan{T})"/> to append values.
	/// </para>
	/// </remarks>
	/// <typeparam name="T0">The buffer type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <param name="t0Components">The values to set</param>
	[ChunkChange]
	public void Set<T0>(Entity entity, ReadOnlySpan<T0> t0Components) where T0 : unmanaged
    {
        ref var entityReference = ref GetEntity(entity);
		SlotOf(in entityReference).WriteBuffer<T0>(entityReference.Slot).Set(t0Components);
	}

	/// <summary>
	/// Sets buffer values for a given entity
	/// </summary>
	/// <remarks>
	/// <para>
	/// This method will overwrite any existing buffer values.
	/// Use <see cref="WriteBuffer{T0}(Entity)"/> and <see cref="WriteBuffer{T}.AddRange(ReadOnlySpan{T})"/> to append values.
	/// </para>
	/// <para>
	/// This method does not check version equality. Prefer <see cref="Set{T0}(Entity, ReadOnlySpan{T0})"/> if the entityId has potentially been recycled.
	/// </para>
	/// </remarks>
	/// <typeparam name="T0">The buffer type</typeparam>
	/// <param name="entity">The target entity</param>
	/// <param name="t0Components">The values to set</param>
	[ChunkChange]
	public void Set<T0>(int entityId, ReadOnlySpan<T0> t0Components) where T0 : unmanaged
	{
		ref var entityReference = ref GetEntity(entityId);
		SlotOf(in entityReference).WriteBuffer<T0>(entityReference.Slot).Set(t0Components);
	}

	/// <summary>
	/// Creates a new <see cref="CommandBuffer"/> for this <see cref="EntityDatabase"/> instance
	/// </summary>
	/// <param name="initialCapacity"></param>
	/// <returns>A new <see cref="CommandBuffer"/></returns>
	public CommandBuffer CreateCommandBuffer(int initialCapacity)
	{
		return new CommandBuffer(this, initialCapacity);
	}

	/// <inheritdoc cref="IDisposable.Dispose"/>
	public void Dispose()
	{
		_entityMap.Dispose();
		Archetypes.Dispose();
		if (_disposeParallelRunner && ParallelRunner is ParallelJobRunner runner)
			runner.Dispose();
	}

	/// <summary>
	/// Trims excess memory and allocations.
	/// </summary>
	/// <remarks>
	/// This method should NOT be called per tick, only periodically when memory is needed.
	/// </remarks>
	/// <param name="keepVersions">If stored entity versions should be persisted. If <c>false</c>, entity versions above the resulting max entity id will be lost.</param>
	[StructuralChange]
	public void TrimExcess(bool keepVersions = true)
	{
		_entityMap.TrimExcess(keepVersions); // drops freed ids past the new end
		Archetypes.TrimExcess();
	}

	/// <summary>
	/// Gets an internal <see cref="EntityReference"/> to a given entity struct. Checks version equality.
	/// </summary>
	/// <param name="entityId">The target entity</param>
	/// <returns>A reference to the entity</returns>
	/// <exception cref="EntityException"></exception>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal ref EntityReference GetEntity(Entity entity)
	{
		ref var entityReference = ref _entityMap.Find(entity.Id);
		if (entityReference.ArchetypeIndex == 0 || entityReference.Version != entity.Version)
			throw ThrowHelper.EntityNotFound(entity.Id);
		return ref entityReference;
	}

	/// <summary>
	/// Gets an internal <see cref="EntityReference"/> to a given entity id
	/// </summary>
	/// <param name="entityId">The target entity</param>
	/// <returns>A reference to the entity</returns>
	/// <exception cref="EntityException"></exception>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal ref EntityReference GetEntity(int entityId)
	{
		ref var entityReference = ref _entityMap.Find(entityId);
		if (entityReference.ArchetypeIndex == 0)
			throw ThrowHelper.EntityNotFound(entityId);
		return ref entityReference;
    }

    /// <summary>
    /// Moves a target entity to a new archetype. New components will be defaulted.
    /// </summary>
    /// <param name="entity">The target entity</param>
    /// <param name="targetArchetype">The target archetype</param>
    [StructuralChange]
	internal void Move(Entity entity, Archetype targetArchetype)
	{
		ref var entityReference = ref GetEntity(entity);
		MoveEntity(entity.Id, ref entityReference, ArchetypeOf(in entityReference), targetArchetype);
	}

	/// <summary>
	/// Gets a new or recycled entity id
	/// </summary>
	/// <param name="entity">The assigned entity</param>
	/// <returns>A <see cref="EntityReference"/> for storing entity data</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private ref EntityReference GetNextEntityId(out Entity entity)
	{
		return ref _entityMap.Allocate(out entity);
	}

	/// <summary>
	/// The archetype a live entity map entry names
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal Archetype ArchetypeOf(in EntityReference reference) => Archetypes.SlotAt(reference.ArchetypeIndex).Archetype;

	/// <summary>
	/// The index table slot of a live entity map entry's archetype: its chunk and offset arrays without
	/// the hop through the archetype object
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal ref ArchetypeSlot SlotOf(in EntityReference reference) => ref Archetypes.SlotAt(reference.ArchetypeIndex);

	/// <summary>
	/// Moves an entity between two <see cref="Archetype"/>'s, cloning matching components
	/// </summary>
	/// <param name="entityId">The entity id to move</param>
	/// <param name="entityReference">A reference to the entity reference entry</param>
	/// <param name="srcArchetype">The <see cref="Archetype"/> to move from</param>
	/// <param name="dstArchetype">The <see cref="Archetype"/> to move to</param>
	internal void MoveEntity(int entityId, ref EntityReference entityReference, Archetype srcArchetype, Archetype dstArchetype)
	{
		// adding a component the entity already has (or removing one it lacks)
		// resolves to the same archetype — a self-move would append a duplicate
		// chunk record and point the entity map one past the chunk count
		if (ReferenceEquals(srcArchetype, dstArchetype))
			return;

		// add new slot, then carry the shared components over
		var srcSlot = entityReference.Slot;
		ref var dstChunk = ref dstArchetype.AddEntity(new Entity(entityId, entityReference.Version), out var dstSlot);
		ref var srcChunk = ref srcArchetype.GetChunk(srcSlot.ChunkIndex);
		srcArchetype.MoveComponents(ref srcChunk, srcSlot.Index, dstArchetype, ref dstChunk, dstSlot.Index);
		srcArchetype.RemoveEntity(srcSlot, out var movedEntity);

		// update reference
		if (movedEntity != entityId)
			_entityMap.Move(movedEntity, in srcSlot);
		entityReference = new EntityReference(dstArchetype.Index, dstSlot, entityReference.Version);
	}

	/// <summary>
	/// Takes a new or recycled id and a row in <paramref name="archetype"/> and records the entity.
	/// Every Create path funnels through here; the row's component values are left for the caller.
	/// </summary>
	/// <param name="archetype">The archetype to create the entity in</param>
	/// <param name="entity">The created entity</param>
	/// <param name="index">The entity's row in the returned chunk</param>
	/// <returns>The chunk holding the new row</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal ref Chunk CreateEntity(Archetype archetype, out Entity entity, out int index)
	{
		ref var entityReference = ref GetNextEntityId(out entity);
		ref var chunk = ref archetype.AddEntity(entity, out var slot);
		entityReference = new EntityReference(archetype.Index, slot, entity.Version);
		EntityCount++;
		index = slot.Index;
		return ref chunk;
	}

	/// <summary>
	/// Creates a copy of the row at <paramref name="srcSlot"/> in <paramref name="archetype"/>
	/// </summary>
	private Entity CloneEntity(Archetype archetype, EntitySlot srcSlot)
	{
		// srcSlot is taken by value: allocating the id can grow the entity map, which hands the old
		// reference array back to the pool cleared
		ref var dstChunk = ref CreateEntity(archetype, out var entity, out var dstIndex);
		archetype.CloneComponents(in srcSlot, ref dstChunk, dstIndex);
		return entity;
	}

	/// <summary>
	/// Removes an entity's row and frees its id (the caller recycles the id)
	/// </summary>
	private void DestroyEntity(int entityId, ref EntityReference entityReference)
	{
		var archetype = ArchetypeOf(in entityReference);
		var slot = entityReference.Slot;
		ref var chunk = ref archetype.GetChunk(slot.ChunkIndex);
		archetype.ClearBuffers(ref chunk, slot.Index);
		archetype.RemoveEntity(in slot, out var movedEntityId);

		if (movedEntityId != entityId)
			_entityMap.Move(movedEntityId, in slot);
		_entityMap.Remove(entityId);
		EntityCount--;
	}
}

