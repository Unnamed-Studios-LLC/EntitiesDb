using System.Runtime.CompilerServices;
using System.Threading;

namespace EntitiesDb;

public class ChangeFilter
{
	internal long InternalVersion;

	internal ChangeFilter(int id, long version, long[] globalChangeVersions)
	{
		Id = id;
		InternalVersion = version;
		GlobalChangeVersions = globalChangeVersions;
		ChangeVersions.Observe(globalChangeVersions, id, version);
	}

	public int Id { get; }
	public long Version => InternalVersion;
	public long[] GlobalChangeVersions { get; }

	public void Reset()
	{
		var version = Volatile.Read(ref GlobalChangeVersions[Id]);
		InternalVersion = version;
		ChangeVersions.Observe(GlobalChangeVersions, Id, version);
	}

	/// <summary>
	/// Consumes a changed chunk's version: this filter's version becomes at least <paramref name="chunkVersion"/>
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal void Observe(long chunkVersion)
	{
		ChangeVersions.InterlockedMax(ref InternalVersion, chunkVersion);
		ChangeVersions.Observe(GlobalChangeVersions, Id, chunkVersion);
	}
}
