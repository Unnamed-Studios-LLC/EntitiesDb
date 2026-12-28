using System;
using System.Runtime.CompilerServices;

namespace EntitiesDb;

[SkipLocalsInit]
internal ref struct ChangeFilterEnumerator
{
	private readonly ReadOnlySpan<Chunk> _chunks;
	private readonly ChangeFilter _changeFilter;
	private readonly int _changeFilterId;
	private readonly long _compareVersion;
	private int _index = -1;
	private int _size = 0;

	public ChangeFilterEnumerator(ReadOnlySpan<Chunk> chunks, ChangeFilter changeFilter, long compareVersion)
	{
		_chunks = chunks;
		_changeFilter = changeFilter;
		_changeFilterId = changeFilter.Id;
		_compareVersion = compareVersion;

		_index = chunks.Length;
	}

	public bool MoveNext()
	{
		unchecked
		{
			if (--_index < 0)
				return false;

			_size = 0;
			for (; _index >= 0; _index--)
			{
				ref readonly var chunk = ref _chunks[_index];
				var chunkVersion = chunk.LocalChangeVersions[_changeFilterId];
				if ((chunkVersion - _compareVersion) <= 0)
				{
					if (_size > 0)
					{
						_index++;
						return true;
					}
					continue;
				}

				_changeFilter.Observe(chunkVersion);
				_size++;
			}

			_index = 0;
			return _size > 0;
		}
	}

	public void Reset()
	{
		_index = _chunks.Length;
	}

	/// <summary>
	/// Partitions evenly, spreading remainders across the first indices
	/// <br/>
	/// e.g size=24, slices=5, sliceSize=4
	/// <br/>
	/// 5, 5, 5, 5, 4
	/// </summary>
	public ChunkRange Current
	{
		get => new(_index, _size);
	}
}
