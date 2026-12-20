using System;
using System.Threading.Tasks;
using Jellyfin.Plugin.SmartLists.Core.Models;

namespace Jellyfin.Plugin.SmartLists.Services.Abstractions
{
    /// <summary>
    /// Generic store interface for smart list persistence (Playlists and Collections)
    /// </summary>
    /// <typeparam name="TDto">The DTO type (SmartPlaylistDto or SmartCollectionDto)</typeparam>
    public interface ISmartListStore<TDto> where TDto : SmartListDto
    {
        /// <summary>
        /// Gets a smart list by ID
        /// </summary>
        Task<TDto?> GetByIdAsync(Guid id);

        /// <summary>
        /// Gets all smart lists of this type
        /// </summary>
        Task<TDto[]> GetAllAsync();

        /// <summary>
        /// Saves a smart list (creates or updates)
        /// </summary>
        Task<TDto> SaveAsync(TDto dto);

        /// <summary>
        /// Saves <paramref name="dto"/> like <see cref="SaveAsync(TDto)"/>, after handing the stored copy of the
        /// list, if there is one, to <paramref name="reconcileWithStored"/> in the same step, so the caller can
        /// take over what was saved since it loaded the list.
        /// </summary>
        Task<TDto> SaveAsync(TDto dto, Action<TDto> reconcileWithStored);

        /// <summary>
        /// Loads the stored list, applies <paramref name="update"/> to it and saves it, as one step that no
        /// other save can interleave with. Returns null, and writes nothing, when the list is not in the store.
        /// </summary>
        Task<TDto?> UpdateAsync(Guid id, Action<TDto> update);

        /// <summary>
        /// Deletes a smart list by ID
        /// </summary>
        Task DeleteAsync(Guid id);
    }
}

