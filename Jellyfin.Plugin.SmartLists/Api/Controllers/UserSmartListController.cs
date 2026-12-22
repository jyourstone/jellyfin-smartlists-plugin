using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.SmartLists.Api.Filters;
using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Enums;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Playlists;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Utilities;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using static Jellyfin.Plugin.SmartLists.Utilities.InputValidator;

namespace Jellyfin.Plugin.SmartLists.Api.Controllers
{
    /// <summary>
    /// User-facing SmartList API controller for creating and managing personal smart playlists.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("Plugins/SmartLists/User")]
    [Produces("application/json")]
    // Rewrites this controller's new { message } / new { error } / string error bodies to
    // RFC 7807 ProblemDetails. See SmartListsProblemDetailsAttribute.
    [SmartListsProblemDetails]
    // Every action requires user page access (admins, or allowed users while the page is enabled);
    // [AllowAnonymous] actions opt out. See RequireUserPageAccessAttribute.
    [RequireUserPageAccess]
    public class UserSmartListController : ControllerBase
    {
        private const int MaxMediaTypesLimit = 50;
        
        private readonly ILogger<UserSmartListController> _logger;
        private readonly IServerApplicationPaths _applicationPaths;
        private readonly IUserManager _userManager;
        private readonly ILibraryManager _libraryManager;
        private readonly IPlaylistManager _playlistManager;
        private readonly ICollectionManager _collectionManager;
        private readonly IUserDataManager _userDataManager;
        private readonly IProviderManager _providerManager;
        private readonly ISessionManager _sessionManager;
        private readonly Services.Shared.RefreshQueueService _refreshQueueService;
        private readonly ILoggerFactory _loggerFactory;
        private readonly Services.Playlists.PlaylistStore _playlistStore;
        private readonly Services.Collections.CollectionStore _collectionStore;
        private readonly Services.Playlists.PlaylistService _playlistService;
        private readonly Services.Collections.CollectionService _collectionService;
        private readonly SmartListImageService _imageService;

        public UserSmartListController(
            ILogger<UserSmartListController> logger,
            IServerApplicationPaths applicationPaths,
            IUserManager userManager,
            ILibraryManager libraryManager,
            IPlaylistManager playlistManager,
            ICollectionManager collectionManager,
            IUserDataManager userDataManager,
            IProviderManager providerManager,
            ISessionManager sessionManager,
            Services.Shared.RefreshQueueService refreshQueueService,
            ILoggerFactory loggerFactory,
            Services.Playlists.PlaylistStore playlistStore,
            Services.Collections.CollectionStore collectionStore,
            Services.Playlists.PlaylistService playlistService,
            Services.Collections.CollectionService collectionService,
            SmartListImageService imageService)
        {
            _logger = logger;
            _applicationPaths = applicationPaths;
            _userManager = userManager;
            _libraryManager = libraryManager;
            _playlistManager = playlistManager;
            _collectionManager = collectionManager;
            _userDataManager = userDataManager;
            _providerManager = providerManager;
            _sessionManager = sessionManager;
            _refreshQueueService = refreshQueueService;
            _loggerFactory = loggerFactory;
            _playlistStore = playlistStore;
            _collectionStore = collectionStore;
            _playlistService = playlistService;
            _collectionService = collectionService;
            _imageService = imageService;
        }

        /// <summary>
        /// Gets the current user's ID from the session.
        /// Returns Guid.Empty if user is not authenticated (does not throw).
        /// </summary>
        private Guid GetCurrentUserId()
        {
            return User.GetUserId();
        }

        /// <summary>
        /// Checks if the current user has permission to manage collections.
        /// </summary>
        private bool CanUserManageCollections()
        {
            var userId = GetCurrentUserId();
            if (userId == Guid.Empty)
            {
                return false;
            }
            
            var user = _userManager.GetUserById(userId);
            
            if (user == null)
            {
                return false;
            }

            // Admins can always create collections (they have access to everything)
            // The "Allow this user to manage collections" checkbox doesn't apply to admins by default
            if (user.HasPermission(PermissionKind.IsAdministrator))
            {
                return true;
            }

            // Check if user has the "Allow this user to manage collections" permission
            // Uses the HasPermission extension method from Jellyfin.Extensions
            return user.HasPermission(PermissionKind.EnableCollectionManagement);
        }

        /// <summary>
        /// Gets all smart playlists for the current user (base endpoint for compatibility with admin page JS).
        /// </summary>
        /// <returns>List of smart playlists owned by the current user.</returns>
        [HttpGet]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<ActionResult<IEnumerable<SmartListDto>>> GetUserPlaylistsBase()
        {
            // Delegate to the main GetUserPlaylists method
            return await GetUserPlaylists().ConfigureAwait(false);
        }

        /// <summary>
        /// Creates a new smart list (playlist or collection) for the current user (base endpoint for compatibility with admin page JS).
        /// </summary>
        /// <param name="list">The smart list to create.</param>
        /// <returns>The created smart list.</returns>
        [HttpPost]
        [ProducesResponseType(StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<ActionResult<SmartListDto>> CreateUserSmartList([FromBody] SmartPlaylistDto? list)
        {
            if (list == null)
            {
                return BadRequest(new { error = "List data is required" });
            }

            try
            {
                var userId = GetCurrentUserId();
                var user = _userManager.GetUserById(userId);
                
                if (user == null)
                {
                    return BadRequest(new { error = "User not found" });
                }

                // Log the incoming type for debugging
                _logger.LogInformation("CreateUserSmartList: Received Type={Type}, Name={Name}", list.Type, list.Name);

                // ===== SECURITY VALIDATION =====
                // Validate the entire smart list structure
                var validationResult = ValidateSmartList(list);
                if (!validationResult.IsValid)
                {
                    _logger.LogWarning("Validation failed for user {UserId} creating list '{Name}': {Error}",
                        userId, list.Name, validationResult.ErrorMessage);
                    return BadRequest(new { error = validationResult.ErrorMessage });
                }

                // A caller on an older client version may still send a legacy field (e.g.
                // HideWhenEmpty). Normalize it before this DTO is saved or used for a refresh.
                list.MigrateLegacyFields();

                // Check if user can create collections
                if (list.Type == Core.Enums.SmartListType.Collection && !CanUserManageCollections())
                {
                    return StatusCode(403, new { error = "You do not have permission to create collections" });
                }

                // Override user selection - always use current user
                // Use "N" format to exclude hyphens (consistent with admin page and API responses)
                list.AllUsers = false;
                list.UserId = userId.ToString("N");
                list.UserPlaylists =
                [
                    new SmartPlaylistDto.UserPlaylistMapping
                    {
                        UserId = userId.ToString("N"),
                        JellyfinPlaylistId = null
                    }
                ];
                // Only the admin page decides it, and a new playlist starts with it off
                list.ListedUsersCanManage = false;

                // Validate required fields (after input validation)
                if (string.IsNullOrWhiteSpace(list.Name))
                {
                    return BadRequest(new { error = $"{(list.Type == Core.Enums.SmartListType.Collection ? "Collection" : "Playlist")} name is required" });
                }

                // Always generate server-side Id on create (prevent overwriting existing lists by user-supplied Id)
                list.Id = Guid.NewGuid().ToString("D");
                
                // Clear storage-related fields to prevent client influence on file persistence (defense-in-depth)
                list.FileName = null;

                if (list.Order == null)
                {
                    list.Order = new OrderDto { SortOptions = [] };
                }

                // Save to appropriate store based on type
                if (list.Type == Core.Enums.SmartListType.Collection)
                {
                    // For collections, we need to use SmartCollectionDto
                    // Use type-safe mapping to convert to SmartCollectionDto, preserving all base class properties
                    var collectionDto = DtoMapper.ToCollectionDto(list);
                    collectionDto.Type = Core.Enums.SmartListType.Collection;
                    collectionDto.UserId = userId.ToString("N");
                    collectionDto.DateCreated = DateTime.UtcNow;

                    var collectionStore = _collectionStore;

                    // Check for duplicate collection names (Jellyfin doesn't allow collections with the same name)
                    var formattedName = Utilities.NameFormatter.FormatPlaylistName(collectionDto.Name);
                    var duplicateCollection = await Utilities.CollectionNameConflict.FindAsync(collectionStore, formattedName, collectionDto.Id).ConfigureAwait(false);
                    
                    if (duplicateCollection != null)
                    {
                        _logger.LogWarning("User {UserId} cannot create collection '{CollectionName}' - a collection with this name already exists", userId, collectionDto.Name);
                        return BadRequest(new ProblemDetails
                        {
                            Title = "Validation Error",
                            Detail = Utilities.InputValidator.BuildCollectionNameConflictDetail(formattedName, Utilities.NameFormatter.FormatPlaylistName(duplicateCollection.Name)),
                            Status = StatusCodes.Status400BadRequest
                        });
                    }

                    var createdCollection = await collectionStore.SaveAsync(collectionDto).ConfigureAwait(false);

                    // Update the auto-refresh cache with the new collection
                    Services.Shared.AutoRefreshService.Instance?.UpdateCollectionInCache(createdCollection);

                    // Clear the rule cache
                    SmartList.ClearRuleCache(_logger);

                    // Enqueue refresh operation to actually create the Jellyfin collection
                    if (createdCollection.Enabled)
                    {
                        _logger.LogDebug("Enqueuing refresh for newly created collection {CollectionName}", createdCollection.Name);
                        var queueItem = new Services.Shared.RefreshQueueItem
                        {
                            ListId = createdCollection.Id ?? Guid.NewGuid().ToString(),
                            ListName = createdCollection.Name,
                            ListType = Core.Enums.SmartListType.Collection,
                            OperationType = Services.Shared.RefreshOperationType.Create,
                            ListData = createdCollection,
                            UserId = createdCollection.UserId,
                            TriggerType = Core.Enums.RefreshTriggerType.Manual
                        };

                        _refreshQueueService.EnqueueOperation(queueItem);
                        _logger.LogInformation("User {UserId} created smart collection '{Name}' and enqueued for refresh", userId, createdCollection.Name);
                    }
                    else
                    {
                        _logger.LogInformation("User {UserId} created disabled smart collection '{Name}' (not enqueued for refresh)", userId, createdCollection.Name);
                    }

                    return CreatedAtAction(nameof(GetSmartList), new { id = createdCollection.Id }, createdCollection);
                }
                else
                {
                    // Set DateCreated for playlists
                    list.DateCreated = DateTime.UtcNow;

                    var store = _playlistStore;
                    var createdPlaylist = await store.SaveAsync(list).ConfigureAwait(false);

                    // Update the auto-refresh cache with the new playlist
                    Services.Shared.AutoRefreshService.Instance?.UpdatePlaylistInCache(createdPlaylist);

                    // Clear the rule cache
                    SmartList.ClearRuleCache(_logger);

                    // Enqueue refresh operation to actually create the Jellyfin playlist
                    if (createdPlaylist.Enabled)
                    {
                        _logger.LogDebug("Enqueuing refresh for newly created playlist {PlaylistName}", createdPlaylist.Name);
                        var queueItem = new Services.Shared.RefreshQueueItem
                        {
                            ListId = createdPlaylist.Id ?? Guid.NewGuid().ToString(),
                            ListName = createdPlaylist.Name,
                            ListType = Core.Enums.SmartListType.Playlist,
                            OperationType = Services.Shared.RefreshOperationType.Create,
                            ListData = createdPlaylist,
                            UserId = userId.ToString("N"),
                            TriggerType = Core.Enums.RefreshTriggerType.Manual
                        };

                        _refreshQueueService.EnqueueOperation(queueItem);
                        _logger.LogInformation("User {UserId} created smart playlist '{Name}' and enqueued for refresh", userId, createdPlaylist.Name);
                    }
                    else
                    {
                        _logger.LogInformation("User {UserId} created disabled smart playlist '{Name}' (not enqueued for refresh)", userId, createdPlaylist.Name);
                    }

                    return CreatedAtAction(nameof(GetSmartList), new { id = createdPlaylist.Id }, createdPlaylist);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating user smart list");
                return StatusCode(500, new { error = "Failed to create smart list" });
            }
        }

        /// <summary>
        /// Gets all smart playlists for the current user.
        /// </summary>
        /// <returns>List of smart playlists owned by the current user.</returns>
        [HttpGet("Playlists")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<ActionResult<IEnumerable<SmartListDto>>> GetUserPlaylists()
        {
            try
            {
                var userId = GetCurrentUserId();
                var normalizedUserId = userId.ToString("N"); // Normalize to format without dashes
                
                // Get both playlists and collections in parallel
                var playlistStore = _playlistStore;
                var collectionStore = _collectionStore;
                
                var playlistTask = playlistStore.GetAllAsync();
                var collectionTask = collectionStore.GetAllAsync();
                await Task.WhenAll(playlistTask, collectionTask).ConfigureAwait(false);
                
                var allPlaylists = await playlistTask;
                var allCollections = await collectionTask;
                
                // Filter playlists where the current user is in the UserPlaylists array or is the UserId owner
                var userPlaylists = allPlaylists.Where(p => IsUserInPlaylist(p, normalizedUserId)).Cast<SmartListDto>();
                
                // Filter collections where the current user is the owner
                var userCollections = allCollections.Where(c => 
                    !string.IsNullOrEmpty(c.UserId) && 
                    Guid.TryParse(c.UserId, out var collectionUserId) &&
                    collectionUserId.ToString("N").Equals(normalizedUserId, StringComparison.OrdinalIgnoreCase)
                ).Cast<SmartListDto>();
                
                // Merge both lists
                var allUserLists = userPlaylists.Concat(userCollections).ToList();

                LibraryManagerHelper.ApplyJellyfinSortKeys(allUserLists, _libraryManager);

                return Ok(allUserLists);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving user playlists");
                return StatusCode(500, new { error = "Failed to retrieve playlists" });
            }
        }

        /// <summary>
        /// Answers for a request about a list that does not exist or is not the caller's, or null when the
        /// request may go on. Called before a request takes the refresh queue's lock: letting go of that lock
        /// drops the queue's caches, which a request that is going to be refused has no business doing.
        /// The endpoint still makes its own checks afterwards, on the copy it then acts on.
        /// </summary>
        private async Task<ActionResult?> RefuseUnlessOwnedAsync(string id)
        {
            if (!Guid.TryParse(id, out var guidId))
            {
                return BadRequest(new { message = "Invalid list ID format" });
            }

            var userId = GetCurrentUserId();
            var playlist = await _playlistStore.GetByIdAsync(guidId).ConfigureAwait(false);
            if (playlist != null)
            {
                return IsUserInPlaylist(playlist, userId.ToString("N")) ? null : Forbid();
            }

            var collection = await _collectionStore.GetByIdAsync(guidId).ConfigureAwait(false);
            if (collection == null)
            {
                return NotFound(new { message = "Smart list not found" });
            }

            if (!Guid.TryParse(collection.UserId, out var ownerId) || ownerId != userId)
            {
                return Forbid();
            }

            return CanUserManageCollections()
                ? null
                : StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = "You do not have permission to manage collections. Contact your administrator to grant the 'Allow this user to manage collections' permission."
                });
        }

        /// <summary>
        /// Checks if a user is associated with a playlist (handles both old UserId and new UserPlaylists formats).
        /// All-users playlists, and playlists for several users unless the admin let them manage it, are
        /// nobody's on the user page.
        /// </summary>
        private static bool IsUserInPlaylist(SmartPlaylistDto playlist, string normalizedUserId)
        {
            if (playlist.AllUsers)
            {
                return false;
            }

            // Only a stored true lets them; a playlist saved before the option existed has no value and stays off
            if (playlist.UserPlaylists is { Count: > 1 } && playlist.ListedUsersCanManage != true)
            {
                return false;
            }

            // Check new format: UserPlaylists array
            if (playlist.UserPlaylists != null && playlist.UserPlaylists.Count > 0)
            {
                foreach (var mapping in playlist.UserPlaylists)
                {
                    if (Guid.TryParse(mapping.UserId, out var mappingUserId))
                    {
                        if (mappingUserId.ToString("N").Equals(normalizedUserId, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            
            // Check old format: single UserId (backwards compatibility)
            if (!string.IsNullOrEmpty(playlist.UserId) && Guid.TryParse(playlist.UserId, out var playlistUserId))
            {
                return playlistUserId.ToString("N").Equals(normalizedUserId, StringComparison.OrdinalIgnoreCase);
            }
            
            return false;
        }

        /// <summary>
        /// Gets a specific smart list (playlist or collection) by ID for the current user.
        /// </summary>
        /// <param name="id">The list ID.</param>
        /// <returns>The smart list.</returns>
        [HttpGet("{id}")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<SmartListDto>> GetSmartList([FromRoute, Required] string id)
        {
            try
            {
                var userId = GetCurrentUserId();
                var normalizedUserId = userId.ToString("N");

                if (!Guid.TryParse(id, out var guidId))
                {
                    return BadRequest(new { message = "Invalid list ID format" });
                }

                // Try playlist first
                var playlistStore = _playlistStore;
                var playlist = await playlistStore.GetByIdAsync(guidId);
                if (playlist != null)
                {
                    // Verify user owns this playlist
                    if (!IsUserInPlaylist(playlist, normalizedUserId))
                    {
                        return Forbid();
                    }

                    playlist.MigrateLegacyFields();
                    return Ok(playlist);
                }

                // Try collection
                var collectionStore = _collectionStore;
                var collection = await collectionStore.GetByIdAsync(guidId);
                if (collection != null)
                {
                    // Verify user owns this collection
                    if (collection.UserId == null || !Guid.TryParse(collection.UserId, out var cUserId) || cUserId != userId)
                    {
                        return Forbid();
                    }

                    collection.MigrateLegacyFields();
                    return Ok(collection);
                }

                return NotFound(new { message = "Smart list not found" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving smart list {ListId}", id);
                return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Error retrieving smart list" });
            }
        }

        /// <summary>
        /// Creates a new smart playlist for the current user.
        /// </summary>
        /// <param name="request">The playlist creation request.</param>
        /// <returns>The created smart playlist.</returns>
        [HttpPost("Playlists")]
        [ProducesResponseType(StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<ActionResult<SmartPlaylistDto>> CreateUserPlaylist([FromBody] CreatePlaylistRequest request)
        {
            try
            {
                var userId = GetCurrentUserId();
                var user = _userManager.GetUserById(userId);
                
                if (user == null)
                {
                    return BadRequest(new { error = "User not found" });
                }

                // ===== SECURITY VALIDATION =====
                // Validate playlist name
                var nameValidation = ValidateName(request.Name);
                if (!nameValidation.IsValid)
                {
                    _logger.LogWarning("Validation failed for user {UserId} creating playlist: {Error}", 
                        userId, nameValidation.ErrorMessage);
                    return BadRequest(new { error = nameValidation.ErrorMessage });
                }

                // Validate request
                if (string.IsNullOrWhiteSpace(request.Name))
                {
                    return BadRequest(new { error = "Playlist name is required" });
                }

                if (request.MediaTypes == null || request.MediaTypes.Count == 0)
                {
                    return BadRequest(new { error = "At least one media type must be selected" });
                }

                // Validate media types count
                if (request.MediaTypes.Count > MaxMediaTypesLimit)
                {
                    return BadRequest(new { error = $"Cannot select more than {MaxMediaTypesLimit} media types" });
                }

                // Create the smart playlist DTO
                var smartPlaylistDto = new SmartPlaylistDto
                {
                    Id = Guid.NewGuid().ToString(),
                    Name = request.Name,
                    Type = Core.Enums.SmartListType.Playlist, // Explicit type
                    UserId = userId.ToString("N"),
                    MediaTypes = request.MediaTypes,
                    ExpressionSets = ConvertRulesToExpressionSets(request.Rules),
                    Enabled = true, // Explicit default
                    DateCreated = DateTime.UtcNow, // Set creation timestamp
                    MaxItems = 0,
                    MaxPlayTimeMinutes = 0,
                    Public = false,
                    AllUsers = false,
                    UserPlaylists =
                    [
                        new SmartPlaylistDto.UserPlaylistMapping
                        {
                            UserId = userId.ToString("N"),
                            JellyfinPlaylistId = null
                        }
                    ]
                };

                // Validate the complete DTO with security checks
                var validationResult = ValidateSmartList(smartPlaylistDto);
                if (!validationResult.IsValid)
                {
                    _logger.LogWarning("Validation failed for user {UserId} creating playlist '{Name}': {Error}", 
                        userId, request.Name, validationResult.ErrorMessage);
                    return BadRequest(new { error = validationResult.ErrorMessage });
                }

                // Save to store
                var store = _playlistStore;
                await store.SaveAsync(smartPlaylistDto).ConfigureAwait(false);

                // Update the auto-refresh cache with the new playlist
                Services.Shared.AutoRefreshService.Instance?.UpdatePlaylistInCache(smartPlaylistDto);

                // Clear the rule cache
                SmartList.ClearRuleCache(_logger);

                // Enqueue refresh operation to actually create the Jellyfin playlist
                if (smartPlaylistDto.Enabled)
                {
                    _logger.LogDebug("Enqueuing refresh for newly created playlist {PlaylistName}", smartPlaylistDto.Name);
                    var queueItem = new Services.Shared.RefreshQueueItem
                    {
                        ListId = smartPlaylistDto.Id ?? Guid.NewGuid().ToString(),
                        ListName = smartPlaylistDto.Name,
                        ListType = Core.Enums.SmartListType.Playlist,
                        OperationType = Services.Shared.RefreshOperationType.Create,
                        ListData = smartPlaylistDto,
                        UserId = userId.ToString("N"),
                        TriggerType = Core.Enums.RefreshTriggerType.Manual
                    };

                    _refreshQueueService.EnqueueOperation(queueItem);
                    _logger.LogInformation("User {UserId} created smart playlist '{Name}' and enqueued for refresh", userId, smartPlaylistDto.Name);
                }
                else
                {
                    _logger.LogInformation("User {UserId} created disabled smart playlist '{Name}' (not enqueued for refresh)", userId, smartPlaylistDto.Name);
                }

                return CreatedAtAction(nameof(GetSmartList), new { id = smartPlaylistDto.Id }, smartPlaylistDto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating user playlist");
                return StatusCode(500, new { error = "Failed to create playlist" });
            }
        }

        /// <summary>
        /// Gets available fields for rules.
        /// </summary>
        [HttpGet("Fields")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public ActionResult<object> GetFields()
        {
            try
            {
                // Use the shared field definitions (DRY principle)
                return Ok(SharedFieldDefinitions.GetAvailableFields());
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving fields");
                return StatusCode(500, new { error = "Failed to retrieve fields" });
            }
        }

        /// <summary>
        /// Gets the current user's capabilities for creating different list types.
        /// </summary>
        /// <returns>User capabilities including collection management permission.</returns>
        [HttpGet("Capabilities")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public ActionResult<object> GetUserCapabilities()
        {
            try
            {
                var canManageCollections = CanUserManageCollections();
                
                return Ok(new
                {
                    CanCreatePlaylists = true,  // All authenticated users can create playlists
                    CanCreateCollections = canManageCollections
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving user capabilities");
                return StatusCode(500, new { error = "Failed to retrieve capabilities" });
            }
        }

        /// <summary>
        /// Converts simple rules to ExpressionSets.
        /// </summary>
        private static List<ExpressionSet> ConvertRulesToExpressionSets(List<SimpleRuleGroup>? ruleGroups)
        {
            var expressionSets = new List<ExpressionSet>();
            
            // Handle null ruleGroups
            if (ruleGroups == null)
            {
                return expressionSets;
            }
            
            foreach (var ruleGroup in ruleGroups)
            {
                var expressions = new List<Expression>();
                
                // Handle null ruleGroup.Rules
                if (ruleGroup.Rules == null)
                {
                    continue;
                }
                
                foreach (var rule in ruleGroup.Rules)
                {
                    expressions.Add(new Expression(
                        rule.Field,
                        rule.Operator,
                        rule.Value ?? string.Empty));
                }
                
                if (expressions.Count > 0)
                {
                    expressionSets.Add(new ExpressionSet
                    {
                        Expressions = expressions,
                        MaxItems = null
                    });
                }
            }
            
            return expressionSets;
        }

        /// <summary>
        /// Request model for creating a playlist.
        /// </summary>
        public class CreatePlaylistRequest
        {
            [Required]
            public string Name { get; set; } = string.Empty;

            [Required]
            public List<string> MediaTypes { get; set; } = [];

            public List<SimpleRuleGroup> Rules { get; set; } = [];
        }

        /// <summary>
        /// Simple rule group model for user input.
        /// Rules within a group are combined with AND.
        /// Groups are combined with OR.
        /// </summary>
        public class SimpleRuleGroup
        {
            public List<SimpleRule> Rules { get; set; } = [];
        }

        /// <summary>
        /// Simple rule model for user input.
        /// </summary>
        public class SimpleRule
        {
            [Required]
            public string Field { get; set; } = string.Empty;
            
            [Required]
            public string Operator { get; set; } = string.Empty;
            
            public string? Value { get; set; }
        }

        /// <summary>
        /// Refreshes all smart lists (playlists and collections) for the current user.
        /// </summary>
        /// <returns>Success message.</returns>
        [HttpPost("refresh-direct")]
        public async Task<ActionResult> RefreshUserLists()
        {
            try
            {
                var userId = GetCurrentUserId();
                var normalizedUserId = userId.ToString("N");
                var playlistStore = _playlistStore;
                var collectionStore = _collectionStore;
                
                // Get all playlists and collections for this user in parallel
                var playlistTask = playlistStore.GetAllAsync();
                var collectionTask = collectionStore.GetAllAsync();
                await Task.WhenAll(playlistTask, collectionTask).ConfigureAwait(false);
                
                // Only what RefreshSmartList would accept: enabled lists, and collections only with the permission
                var allPlaylists = await playlistTask;
                var ownPlaylists = allPlaylists.Where(p => IsUserInPlaylist(p, normalizedUserId)).ToList();
                var playlists = ownPlaylists.Where(p => p.Enabled).ToList();
                
                var canManageCollections = CanUserManageCollections();
                var allCollections = await collectionTask;
                var ownCollections = allCollections
                    .Where(c => c.UserId != null && Guid.TryParse(c.UserId, out var cUserId) && cUserId == userId)
                    .ToList();
                var collections = ownCollections.Where(c => canManageCollections && c.Enabled).ToList();
                
                var totalLists = playlists.Count + collections.Count;
                
                // The user page shows the message as it is, so it says how many of the user's lists were left out
                var skippedCount = ownPlaylists.Count + ownCollections.Count - totalLists;
                var skippedNote = skippedCount > 0
                    ? $" Skipped {skippedCount}: disabled lists are not refreshed, and collections need the permission to manage collections."
                    : string.Empty;
                
                if (totalLists == 0)
                {
                    return Ok(new { message = "No lists to refresh." + skippedNote, queuedCount = 0, skippedCount });
                }
                
                // Queue refresh operations for all user's lists
                int queuedCount = 0;
                
                foreach (var playlist in playlists)
                {
                    EnqueueRefreshOperation(playlist.Id, playlist.Name, playlist.Type, playlist, normalizedUserId);
                    queuedCount++;
                }
                
                foreach (var collection in collections)
                {
                    EnqueueRefreshOperation(collection.Id, collection.Name, collection.Type, collection, normalizedUserId);
                    queuedCount++;
                }
                
                _logger.LogInformation("Queued {QueuedCount} list(s) for refresh for user {UserId}", queuedCount, userId);
                
                return Ok(new
                {
                    message = $"Queued {queuedCount} list(s) for refresh. They will be processed in the background." + skippedNote,
                    queuedCount = queuedCount,
                    skippedCount
                });
            }
            catch (UnauthorizedAccessException ex)
            {
                return Unauthorized(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error queueing user lists for refresh");
                return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Error queueing lists for refresh" });
            }
        }

        /// <summary>
        /// Enable a smart list (playlist or collection) for the current user.
        /// </summary>
        /// <param name="id">The list ID.</param>
        /// <returns>Success message.</returns>
        [HttpPost("{id}/enable")]
        public async Task<ActionResult> EnableSmartList([FromRoute, Required] string id)
        {
            try
            {
                var userId = GetCurrentUserId();
                var normalizedUserId = userId.ToString("N");
                
                return await ExecuteListAction(
                    id,
                    async playlist =>
                    {
                        var playlistStore = _playlistStore;
                        var originalEnabledState = playlist.Enabled;
                        playlist.Enabled = true;

                        try
                        {
                            // Only the enabled state is this request's to change, so it goes onto the
                            // latest stored copy, and only if that copy is still this user's: an admin edit
                            // saved meanwhile can have taken the list out of their hands
                            var stillTheirs = true;
                            var enabledPlaylist = await playlistStore.UpdateAsync(Guid.Parse(id), latest =>
                            {
                                stillTheirs = IsUserInPlaylist(latest, GetCurrentUserId().ToString("N"));
                                if (stillTheirs)
                                {
                                    latest.Enabled = true;
                                }
                            });
                            if (enabledPlaylist == null)
                            {
                                return NotFound(new { message = "Smart list not found" });
                            }

                            if (!stillTheirs)
                            {
                                return Forbid();
                            }

                            Services.Shared.AutoRefreshService.Instance?.UpdatePlaylistInCache(enabledPlaylist);

                            // Enqueue refresh operation
                            try
                            {
                                EnqueueRefreshOperation(playlist.Id, playlist.Name, playlist.Type, playlist, normalizedUserId);
                            }
                            catch (Exception enqueueEx)
                            {
                                _logger.LogWarning(enqueueEx, "Failed to enqueue refresh for enabled playlist '{Name}', but enable succeeded", playlist.Name);
                            }

                            _logger.LogInformation("Enabled smart playlist: {PlaylistId} - {PlaylistName}", id, playlist.Name);
                            return Ok(new { message = $"Smart playlist '{playlist.Name}' has been enabled" });
                        }
                        catch (Exception ex)
                        {
                            playlist.Enabled = originalEnabledState;
                            _logger.LogError(ex, "Failed to enable Jellyfin playlist for {PlaylistId} - {PlaylistName}", id, playlist.Name);
                            throw;
                        }
                    },
                    async collection =>
                    {
                        var collectionStore = _collectionStore;
                        var originalEnabledState = collection.Enabled;
                        collection.Enabled = true;

                        try
                        {
                            // See the playlist branch: only if the latest stored copy is still this user's
                            var stillTheirs = true;
                            var enabledCollection = await collectionStore.UpdateAsync(Guid.Parse(id), latest =>
                            {
                                stillTheirs = Guid.TryParse(latest.UserId, out var ownerId) && ownerId == GetCurrentUserId();
                                if (stillTheirs)
                                {
                                    latest.Enabled = true;
                                }
                            });
                            if (enabledCollection == null)
                            {
                                return NotFound(new { message = "Smart list not found" });
                            }

                            if (!stillTheirs)
                            {
                                return Forbid();
                            }

                            Services.Shared.AutoRefreshService.Instance?.UpdateCollectionInCache(enabledCollection);

                            // Enqueue refresh operation
                            try
                            {
                                EnqueueRefreshOperation(collection.Id, collection.Name, collection.Type, collection, normalizedUserId);
                            }
                            catch (Exception enqueueEx)
                            {
                                _logger.LogWarning(enqueueEx, "Failed to enqueue refresh for enabled collection '{Name}', but enable succeeded", collection.Name);
                            }

                            _logger.LogInformation("Enabled smart collection: {CollectionId} - {CollectionName}", id, collection.Name);
                            return Ok(new { message = $"Smart collection '{collection.Name}' has been enabled" });
                        }
                        catch (Exception ex)
                        {
                            collection.Enabled = originalEnabledState;
                            _logger.LogError(ex, "Failed to enable Jellyfin collection for {CollectionId} - {CollectionName}", id, collection.Name);
                            throw;
                        }
                    });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error enabling smart list {ListId}", id);
                return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Error enabling smart list" });
            }
        }

        /// <summary>
        /// Disable a smart list (playlist or collection) for the current user.
        /// </summary>
        /// <param name="id">The list ID.</param>
        /// <returns>Success message.</returns>
        [HttpPost("{id}/disable")]
        public async Task<ActionResult> DisableSmartList([FromRoute, Required] string id)
        {
            try
            {
                if (await RefuseUnlessOwnedAsync(id).ConfigureAwait(false) is { } refusal)
                {
                    return refusal;
                }

                // Serialize against the refresh queue: disabling deletes the Jellyfin items a running
                // refresh of this list is writing to, so wait for the operation in flight.
                using var processingLock = await _refreshQueueService.AcquireProcessingLockAsync().ConfigureAwait(false);

                return await ExecuteListAction(
                    id,
                    async playlist =>
                    {
                        var playlistStore = _playlistStore;
                        var originalEnabledState = playlist.Enabled;
                        playlist.Enabled = false;

                        try
                        {
                            var playlistService = _playlistService;
                            // The service clears the IDs of successfully deleted playlists on the
                            // DTO; failed deletions keep their ID so deletion can be retried later
                            await playlistService.DeleteAllJellyfinPlaylistsForUsersAsync(playlist);

                            // Edits do not wait for the lock above, so write just this change onto the
                            // latest stored copy. An admin edit saved meanwhile can have taken the list out of
                            // this user's hands; then it is no longer theirs to turn off. The Jellyfin items
                            // are gone by then, so their IDs are cleared either way; that edit queued its own
                            // refresh, which runs once the lock is let go and writes them again.
                            var stillTheirs = true;
                            var disabledPlaylist = await playlistStore.UpdateAsync(Guid.Parse(id), latest =>
                            {
                                RefreshWriteBack.CopyJellyfinIds(playlist, latest);
                                stillTheirs = IsUserInPlaylist(latest, GetCurrentUserId().ToString("N"));
                                if (stillTheirs)
                                {
                                    latest.Enabled = false;
                                }
                            }) ?? throw new InvalidOperationException($"Smart playlist {id} could not be saved as disabled; its config can no longer be read");
                            if (!stillTheirs)
                            {
                                return Forbid();
                            }

                            Services.Shared.AutoRefreshService.Instance?.UpdatePlaylistInCache(disabledPlaylist);

                            _logger.LogInformation("Disabled smart playlist: {PlaylistId} - {PlaylistName}", id, playlist.Name);
                            return Ok(new { message = $"Smart playlist '{playlist.Name}' has been disabled" });
                        }
                        catch (Exception ex)
                        {
                            playlist.Enabled = originalEnabledState;
                            _logger.LogError(ex, "Failed to disable Jellyfin playlist for {PlaylistId} - {PlaylistName}", id, playlist.Name);
                            throw;
                        }
                    },
                    async collection =>
                    {
                        var collectionStore = _collectionStore;
                        var originalEnabledState = collection.Enabled;
                        collection.Enabled = false;

                        try
                        {
                            // DisableAsync (via DeleteAsync) clears the ID if the Jellyfin collection
                            // is gone; a failed deletion keeps it so deletion can be retried later
                            var collectionService = _collectionService;
                            await collectionService.DisableAsync(collection);

                            var stillTheirs = true;
                            var disabledCollection = await collectionStore.UpdateAsync(Guid.Parse(id), latest =>
                            {
                                RefreshWriteBack.CopyJellyfinIds(collection, latest);
                                stillTheirs = Guid.TryParse(latest.UserId, out var ownerId) && ownerId == GetCurrentUserId();
                                if (stillTheirs)
                                {
                                    latest.Enabled = false;
                                }
                            }) ?? throw new InvalidOperationException($"Smart collection {id} could not be saved as disabled; its config can no longer be read");
                            if (!stillTheirs)
                            {
                                return Forbid();
                            }

                            Services.Shared.AutoRefreshService.Instance?.UpdateCollectionInCache(disabledCollection);

                            _logger.LogInformation("Disabled smart collection: {CollectionId} - {CollectionName}", id, collection.Name);
                            return Ok(new { message = $"Smart collection '{collection.Name}' has been disabled" });
                        }
                        catch (Exception ex)
                        {
                            collection.Enabled = originalEnabledState;
                            _logger.LogError(ex, "Failed to disable Jellyfin collection for {CollectionId} - {CollectionName}", id, collection.Name);
                            throw;
                        }
                    });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error disabling smart list {ListId}", id);
                return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Error disabling smart list" });
            }
        }

        /// <summary>
        /// Update a smart list (playlist or collection) for the current user.
        /// </summary>
        /// <param name="id">The list ID.</param>
        /// <param name="list">The updated smart list.</param>
        /// <returns>The updated smart list.</returns>
        [HttpPut("{id}")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<SmartListDto>> UpdateSmartList([FromRoute, Required] string id, [FromBody, Required] SmartListDto list)
        {
            if (list == null)
            {
                return BadRequest(new { message = "List data is required" });
            }

            try
            {
                var userId = GetCurrentUserId();
                var normalizedUserId = userId.ToString("N");

                if (!Guid.TryParse(id, out var guidId))
                {
                    return BadRequest(new { message = "Invalid list ID format" });
                }

                // Ensure the list ID matches
                if (list.Id != id)
                {
                    list.Id = id;
                }

                // A caller on an older client version may still send a legacy field (e.g.
                // HideWhenEmpty). Normalize it before this DTO is used for anything below --
                // including the playlist<->collection conversion paths, which bypass the
                // per-branch update logic entirely.
                list.MigrateLegacyFields();

                // The same goes for what only the admin page may decide. Reset here, so every branch
                // below gets it, the collection-to-playlist conversion included.
                if (list is SmartPlaylistDto requestedPlaylist)
                {
                    requestedPlaylist.AllUsers = false;
                    requestedPlaylist.ListedUsersCanManage = null;
                }

                if (await RefuseUnlessOwnedAsync(id).ConfigureAwait(false) is { } refusal)
                {
                    return refusal;
                }

                // Determine if it's a playlist or collection and update accordingly
                // An edit that deletes Jellyfin items waits for the operation in flight; see the method.
                // This endpoint keeps the stored users, so only turning the list off or converting it counts
                using var processingLock = await _refreshQueueService.AcquireProcessingLockForEditAsync(guidId, list, canChangeUsers: false).ConfigureAwait(false);

                var playlistStore = _playlistStore;
                var collectionStore = _collectionStore;
                var existingPlaylist = await playlistStore.GetByIdAsync(guidId);
                
                if (existingPlaylist != null)
                {
                    // Verify user owns this playlist
                    if (!IsUserInPlaylist(existingPlaylist, normalizedUserId))
                    {
                        return Forbid();
                    }

                    // Whether to wait for the queue was decided on an earlier read of the list. If another
                    // request changed it since, so that this edit now deletes Jellyfin items, it must not run
                    // without the lock.
                    if (processingLock == null && Services.Shared.RefreshQueueService.EditDeletesJellyfinItems(existingPlaylist, list, canChangeUsers: false, userManager: null))
                    {
                        return Conflict(new { message = "The list was changed by another request while this edit was being saved. Reload it and try again." });
                    }

                    // Handle type conversion: playlist → collection
                    if (list.Type == Core.Enums.SmartListType.Collection)
                    {
                        // Check collection management permission before converting
                        if (!CanUserManageCollections())
                        {
                            return StatusCode(StatusCodes.Status403Forbidden, new 
                            { 
                                message = "You do not have permission to create collections. Contact your administrator to grant the 'Allow this user to manage collections' permission." 
                            });
                        }

                        return await ConvertPlaylistToCollectionAsync(list, existingPlaylist, id, guidId, userId, normalizedUserId).ConfigureAwait(false);
                    }

                    // Normal playlist update - Convert to SmartPlaylistDto
                    var playlistDto = list as SmartPlaylistDto ?? DtoMapper.ToPlaylistDto(list);

                    // Preserve the original filename, user ownership, and type
                    playlistDto.FileName = existingPlaylist.FileName;
                    playlistDto.AllUsers = false;
                    playlistDto.UserId = existingPlaylist.UserId;
                    playlistDto.UserPlaylists = existingPlaylist.UserPlaylists;
                    playlistDto.Type = Core.Enums.SmartListType.Playlist;
                    
                    // Preserve original creation timestamp
                    if (existingPlaylist.DateCreated.HasValue)
                    {
                        playlistDto.DateCreated = existingPlaylist.DateCreated;
                    }

                    // Preserve existing CustomImages (images are managed separately via upload/delete endpoints)
                    if (existingPlaylist.CustomImages != null && existingPlaylist.CustomImages.Count > 0)
                    {
                        playlistDto.CustomImages = new Dictionary<string, string>(existingPlaylist.CustomImages);
                    }

                    // Preserve creator information if not already set
                    if (string.IsNullOrEmpty(playlistDto.CreatedByUserId) && !string.IsNullOrEmpty(existingPlaylist.CreatedByUserId))
                    {
                        playlistDto.CreatedByUserId = existingPlaylist.CreatedByUserId;
                    }

                    // Validate the updated playlist
                    var validationResult = ValidateSmartList(playlistDto);
                    if (!validationResult.IsValid)
                    {
                        _logger.LogWarning("Validation failed for user {UserId} updating playlist '{Name}': {Error}",
                            userId, playlistDto.Name, validationResult.ErrorMessage);
                        return BadRequest(new { error = validationResult.ErrorMessage });
                    }

                    // Turning the list off removes its Jellyfin playlists, as the Disable action does. The
                    // service clears the IDs of the playlists it removed on the mappings playlistDto shares.
                    if (existingPlaylist.Enabled && !playlistDto.Enabled)
                    {
                        await _playlistService.DeleteAllJellyfinPlaylistsForUsersAsync(existingPlaylist);
                    }

                    // Save updated playlist against the latest stored copy: an edit that did not wait for the
                    // queue can land just after a refresh of this list finished, and the custom images belong
                    // to the image endpoints. So does whether the listed users may manage it, which only the
                    // admin page decides: one who switched it off during this edit is not undone.
                    if (await playlistStore.SaveExistingAsync(playlistDto, stored =>
                        {
                            RefreshWriteBack.CopyToEdit(stored, playlistDto, processingLock != null);
                            playlistDto.ListedUsersCanManage = stored.ListedUsersCanManage;
                        }) == null)
                    {
                        // Deleted or converted by another request while this edit was being saved
                        return NotFound(new { message = "Smart playlist not found" });
                    }
                    
                    // Update cache
                    Services.Shared.AutoRefreshService.Instance?.UpdatePlaylistInCache(playlistDto);

                    // Clear rule cache
                    SmartList.ClearRuleCache(_logger);

                    // Enqueue refresh if enabled
                    if (playlistDto.Enabled)
                    {
                        try
                        {
                            EnqueueRefreshOperation(playlistDto.Id, playlistDto.Name, playlistDto.Type, playlistDto, normalizedUserId);
                        }
                        catch (Exception enqueueEx)
                        {
                            _logger.LogWarning(enqueueEx, "Failed to enqueue refresh for updated playlist '{Name}', but update succeeded", playlistDto.Name);
                        }
                    }

                    _logger.LogInformation("User {UserId} updated smart playlist '{Name}'", userId, playlistDto.Name);
                    return Ok(playlistDto);
                }

                // Try collection
                var existingCollection = await collectionStore.GetByIdAsync(guidId);
                
                if (existingCollection != null)
                {
                    // Verify user owns this collection
                    if (existingCollection.UserId == null || !Guid.TryParse(existingCollection.UserId, out var cUserId) || cUserId != userId)
                    {
                        return Forbid();
                    }

                    // See the playlist branch: the list changed since the decision not to wait for the queue
                    if (processingLock == null && Services.Shared.RefreshQueueService.EditDeletesJellyfinItems(existingCollection, list, canChangeUsers: false, userManager: null))
                    {
                        return Conflict(new { message = "The list was changed by another request while this edit was being saved. Reload it and try again." });
                    }

                    // Enforce collection management permission (for both updating and converting)
                    if (!CanUserManageCollections())
                    {
                        return StatusCode(StatusCodes.Status403Forbidden, new 
                        { 
                            message = "You do not have permission to manage collections. Contact your administrator to grant the 'Allow this user to manage collections' permission." 
                        });
                    }

                    // Handle type conversion: collection → playlist
                    if (list.Type == Core.Enums.SmartListType.Playlist)
                    {
                        return await ConvertCollectionToPlaylistAsync(list, existingCollection, id, guidId, userId, normalizedUserId).ConfigureAwait(false);
                    }

                    // Normal collection update - Convert to SmartCollectionDto
                    var collectionDto = list as SmartCollectionDto ?? DtoMapper.ToCollectionDto(list);

                    // Preserve the original filename, user ownership, and type
                    collectionDto.FileName = existingCollection.FileName;
                    collectionDto.UserId = existingCollection.UserId;
                    collectionDto.Type = Core.Enums.SmartListType.Collection;
                    
                    // Preserve original creation timestamp
                    if (existingCollection.DateCreated.HasValue)
                    {
                        collectionDto.DateCreated = existingCollection.DateCreated;
                    }
                    
                    // Preserve creator information if not already set
                    if (string.IsNullOrEmpty(collectionDto.CreatedByUserId) && !string.IsNullOrEmpty(existingCollection.CreatedByUserId))
                    {
                        collectionDto.CreatedByUserId = existingCollection.CreatedByUserId;
                    }

                    // Preserve existing CustomImages from the stored collection
                    // (images are managed separately via upload/delete endpoints)
                    if (existingCollection.CustomImages != null && existingCollection.CustomImages.Count > 0)
                    {
                        collectionDto.CustomImages = new Dictionary<string, string>(existingCollection.CustomImages);
                    }

                    // Validate the updated collection
                    var validationResult = ValidateSmartList(collectionDto);
                    if (!validationResult.IsValid)
                    {
                        _logger.LogWarning("Validation failed for user {UserId} updating collection '{Name}': {Error}",
                            userId, collectionDto.Name, validationResult.ErrorMessage);
                        return BadRequest(new { error = validationResult.ErrorMessage });
                    }

                    // Check for duplicate collection names (Jellyfin doesn't allow collections with the same name)
                    // Only check if the name is changing
                    bool nameChanging = !string.Equals(existingCollection.Name, collectionDto.Name, StringComparison.OrdinalIgnoreCase);
                    if (nameChanging)
                    {
                        var formattedName = Utilities.NameFormatter.FormatPlaylistName(collectionDto.Name);
                        var duplicateCollection = await Utilities.CollectionNameConflict.FindAsync(collectionStore, formattedName, collectionDto.Id).ConfigureAwait(false);
                        
                        if (duplicateCollection != null)
                        {
                            _logger.LogWarning("User {UserId} cannot update collection '{OldName}' to '{NewName}' - a collection with this name already exists", 
                                userId, existingCollection.Name, collectionDto.Name);
                            return BadRequest(new ProblemDetails
                            {
                                Title = "Validation Error",
                                Detail = Utilities.InputValidator.BuildCollectionNameConflictDetail(formattedName, Utilities.NameFormatter.FormatPlaylistName(duplicateCollection.Name)),
                                Status = StatusCodes.Status400BadRequest
                            });
                        }
                    }

                    // Turning the list off removes its Jellyfin collection, as the Disable action does; the
                    // service clears the ID once the collection is gone
                    if (existingCollection.Enabled && !collectionDto.Enabled)
                    {
                        await _collectionService.DisableAsync(existingCollection);
                        collectionDto.JellyfinCollectionId = existingCollection.JellyfinCollectionId;
                    }

                    // Save updated collection against the latest stored copy: an edit that did not wait for the
                    // queue can land just after a refresh of this list finished, and the custom images belong
                    // to the image endpoints
                    if (await collectionStore.SaveExistingAsync(collectionDto, stored => RefreshWriteBack.CopyToEdit(stored, collectionDto, processingLock != null)) == null)
                    {
                        // Deleted or converted by another request while this edit was being saved
                        return NotFound(new { message = "Smart collection not found" });
                    }
                    
                    // Update cache
                    Services.Shared.AutoRefreshService.Instance?.UpdateCollectionInCache(collectionDto);

                    // Clear rule cache
                    SmartList.ClearRuleCache(_logger);

                    // Enqueue refresh if enabled
                    if (collectionDto.Enabled)
                    {
                        try
                        {
                            EnqueueRefreshOperation(collectionDto.Id, collectionDto.Name, collectionDto.Type, collectionDto, normalizedUserId);
                        }
                        catch (Exception enqueueEx)
                        {
                            _logger.LogWarning(enqueueEx, "Failed to enqueue refresh for updated collection '{Name}', but update succeeded", collectionDto.Name);
                        }
                    }

                    _logger.LogInformation("User {UserId} updated smart collection '{Name}'", userId, collectionDto.Name);
                    return Ok(collectionDto);
                }

                return NotFound(new { message = "Smart list not found" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating smart list {ListId}", id);
                return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Error updating smart list" });
            }
        }

        /// <summary>
        /// Delete a smart list (playlist or collection) for the current user.
        /// </summary>
        /// <param name="id">The list ID.</param>
        /// <param name="deleteJellyfinList">Whether to delete the actual Jellyfin list or just the configuration.</param>
        /// <returns>No content on success.</returns>
        [HttpDelete("{id}")]
        public async Task<ActionResult> DeleteSmartList([FromRoute, Required] string id, [FromQuery] bool deleteJellyfinList = true)
        {
            try
            {
                var userId = GetCurrentUserId();
                var normalizedUserId = userId.ToString("N");

                if (!Guid.TryParse(id, out var guidId))
                {
                    return BadRequest(new { message = "Invalid list ID format" });
                }

                if (await RefuseUnlessOwnedAsync(id).ConfigureAwait(false) is { } refusal)
                {
                    return refusal;
                }

                // Serialize against the refresh queue: an operation that already reloaded this list
                // would otherwise finish after the delete and recreate what was just removed.
                using var processingLock = await _refreshQueueService.AcquireProcessingLockAsync().ConfigureAwait(false);

                // Try playlist first
                var playlist = await _playlistStore.GetByIdAsync(guidId);
                if (playlist != null)
                {
                    // Verify user owns this playlist
                    if (!IsUserInPlaylist(playlist, normalizedUserId))
                    {
                        return Forbid();
                    }

                    await _playlistService.DeleteSmartListAsync(guidId, playlist, deleteJellyfinList, _playlistStore).ConfigureAwait(false);
                    return NoContent();
                }

                // Try collection
                var collection = await _collectionStore.GetByIdAsync(guidId);
                if (collection != null)
                {
                    // Verify user owns this collection
                    if (collection.UserId == null || !Guid.TryParse(collection.UserId, out var cUserId) || cUserId != userId)
                    {
                        return Forbid();
                    }

                    // Enforce collection management permission
                    if (!CanUserManageCollections())
                    {
                        return StatusCode(StatusCodes.Status403Forbidden, new
                        {
                            message = "You do not have permission to manage collections. Contact your administrator to grant the 'Allow this user to manage collections' permission."
                        });
                    }

                    await _collectionService.DeleteSmartListAsync(guidId, collection, deleteJellyfinList, _collectionStore).ConfigureAwait(false);
                    return NoContent();
                }

                return NotFound(new { message = "Smart list not found" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting smart list {ListId}", id);
                return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Error deleting smart list" });
            }
        }

        /// <summary>
        /// Trigger a refresh of a specific smart list (playlist or collection) for the current user.
        /// </summary>
        /// <param name="id">The list ID.</param>
        /// <returns>Success message.</returns>
        [HttpPost("{id}/refresh")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult> RefreshSmartList([FromRoute, Required] string id)
        {
            try
            {
                var userId = GetCurrentUserId();
                var normalizedUserId = userId.ToString("N");

                return await ExecuteListAction(
                    id,
                    playlist =>
                    {
                        // Validate that the playlist is enabled before allowing refresh
                        if (playlist.Enabled == false)
                        {
                            _logger.LogWarning("User {UserId} attempted to refresh disabled playlist '{Name}'", userId, playlist.Name);
                            return Task.FromResult<ActionResult>(BadRequest(new { message = $"Cannot refresh disabled playlist '{playlist.Name}'. Please enable the playlist first." }));
                        }
                        
                        try
                        {
                            EnqueueRefreshOperation(playlist.Id, playlist.Name, playlist.Type, playlist, normalizedUserId);
                            _logger.LogInformation("User {UserId} enqueued refresh for playlist '{Name}'", userId, playlist.Name);
                            return Task.FromResult<ActionResult>(Ok(new { message = $"Playlist '{playlist.Name}' refresh has been queued" }));
                        }
                        catch (Exception enqueueEx)
                        {
                            _logger.LogError(enqueueEx, "Failed to enqueue refresh for playlist '{Name}'", playlist.Name);
                            return Task.FromResult<ActionResult>(StatusCode(StatusCodes.Status500InternalServerError, new { message = "Failed to queue playlist refresh" }));
                        }
                    },
                    collection =>
                    {
                        // Validate that the collection is enabled before allowing refresh
                        if (collection.Enabled == false)
                        {
                            _logger.LogWarning("User {UserId} attempted to refresh disabled collection '{Name}'", userId, collection.Name);
                            return Task.FromResult<ActionResult>(BadRequest(new { message = $"Cannot refresh disabled collection '{collection.Name}'. Please enable the collection first." }));
                        }
                        
                        try
                        {
                            EnqueueRefreshOperation(collection.Id, collection.Name, collection.Type, collection, normalizedUserId);
                            _logger.LogInformation("User {UserId} enqueued refresh for collection '{Name}'", userId, collection.Name);
                            return Task.FromResult<ActionResult>(Ok(new { message = $"Collection '{collection.Name}' refresh has been queued" }));
                        }
                        catch (Exception enqueueEx)
                        {
                            _logger.LogError(enqueueEx, "Failed to enqueue refresh for collection '{Name}'", collection.Name);
                            return Task.FromResult<ActionResult>(StatusCode(StatusCodes.Status500InternalServerError, new { message = "Failed to queue collection refresh" }));
                        }
                    });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error refreshing smart list {ListId}", id);
                return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Error refreshing smart list" });
            }
        }

        /// <summary>
        /// Helper method to find a smart list (playlist or collection) and execute an action on it.
        /// This reduces code duplication across Enable, Disable, and Refresh operations.
        /// </summary>
        /// <param name="id">The list ID.</param>
        /// <param name="playlistAction">Action to perform on a playlist.</param>
        /// <param name="collectionAction">Action to perform on a collection.</param>
        /// <returns>ActionResult from the executed action.</returns>
        private async Task<ActionResult> ExecuteListAction(
            string id,
            Func<SmartPlaylistDto, Task<ActionResult>> playlistAction,
            Func<SmartCollectionDto, Task<ActionResult>> collectionAction)
        {
            var userId = GetCurrentUserId();
            var normalizedUserId = userId.ToString("N");

            if (!Guid.TryParse(id, out var guidId))
            {
                return BadRequest(new { message = "Invalid list ID format" });
            }

            // Try playlist first
            var playlistStore = _playlistStore;
            var playlist = await playlistStore.GetByIdAsync(guidId);
            if (playlist != null)
            {
                // Verify user owns this playlist
                if (!IsUserInPlaylist(playlist, normalizedUserId))
                {
                    return Forbid();
                }

                return await playlistAction(playlist);
            }

            // Try collection
            var collectionStore = _collectionStore;
            var collection = await collectionStore.GetByIdAsync(guidId);
            if (collection != null)
            {
                // Verify user owns this collection
                if (collection.UserId == null || !Guid.TryParse(collection.UserId, out var cUserId) || cUserId != userId)
                {
                    return Forbid();
                }

                // Enforce collection management permission for all collection operations
                if (!CanUserManageCollections())
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new 
                    { 
                        message = "You do not have permission to manage collections. Contact your administrator to grant the 'Allow this user to manage collections' permission." 
                    });
                }

                return await collectionAction(collection);
            }

            return NotFound(new { message = "Smart list not found" });
        }

        /// <summary>
        /// Converts a playlist to a collection, handling validation, save, delete, and rollback operations.
        /// </summary>
        /// <param name="list">The updated list DTO from the client.</param>
        /// <param name="existingPlaylist">The existing playlist to convert.</param>
        /// <param name="id">The list ID.</param>
        /// <param name="guidId">The parsed Guid ID.</param>
        /// <param name="userId">The current user ID.</param>
        /// <param name="normalizedUserId">The normalized user ID.</param>
        /// <returns>ActionResult with the converted collection or error.</returns>
        private async Task<ActionResult<SmartListDto>> ConvertPlaylistToCollectionAsync(
            SmartListDto list,
            SmartPlaylistDto existingPlaylist,
            string id,
            Guid guidId,
            Guid userId,
            string normalizedUserId)
        {
            _logger.LogInformation("User {UserId} converting playlist '{Name}' to collection", userId, existingPlaylist.Name);
            
            // Convert to collection DTO
            var collectionDto = list as SmartCollectionDto ?? DtoMapper.ToCollectionDto(list);
            collectionDto.Id = id;
            collectionDto.FileName = existingPlaylist.FileName;
            collectionDto.JellyfinCollectionId = null;
            collectionDto.Type = Core.Enums.SmartListType.Collection;
            
            // Set owner to current user (they're converting their own playlist)
            // Use "N" format (no dashes) to match client-side normalization
            collectionDto.UserId = userId.ToString("N").ToLowerInvariant();
            
            // Preserve original creation timestamp
            if (existingPlaylist.DateCreated.HasValue)
            {
                collectionDto.DateCreated = existingPlaylist.DateCreated;
            }

            // Preserve existing CustomImages (images are managed separately via upload/delete endpoints)
            if (existingPlaylist.CustomImages != null && existingPlaylist.CustomImages.Count > 0)
            {
                collectionDto.CustomImages = new Dictionary<string, string>(existingPlaylist.CustomImages);
            }

            // Preserve creator information
            if (string.IsNullOrEmpty(collectionDto.CreatedByUserId) && !string.IsNullOrEmpty(existingPlaylist.CreatedByUserId))
            {
                collectionDto.CreatedByUserId = existingPlaylist.CreatedByUserId;
            }

            // Validate the collection
            var conversionValidationResult = ValidateSmartList(collectionDto);
            if (!conversionValidationResult.IsValid)
            {
                _logger.LogWarning("Validation failed for user {UserId} converting playlist to collection '{Name}': {Error}", 
                    userId, collectionDto.Name, conversionValidationResult.ErrorMessage);
                return BadRequest(new { error = conversionValidationResult.ErrorMessage });
            }
            
            var collectionStore = _collectionStore;
            var playlistStore = _playlistStore;

            // A converted playlist becomes a collection, so it must clear the same folder-collision check
            // as a created or renamed one.
            var convertedFormattedName = Utilities.NameFormatter.FormatPlaylistName(collectionDto.Name);
            var conversionDuplicate = await Utilities.CollectionNameConflict.FindAsync(collectionStore, convertedFormattedName, collectionDto.Id).ConfigureAwait(false);

            if (conversionDuplicate != null)
            {
                _logger.LogWarning("User {UserId} cannot convert playlist '{PlaylistName}' to a collection - a collection with a conflicting name already exists", userId, existingPlaylist.Name);
                return BadRequest(new ProblemDetails
                {
                    Title = "Validation Error",
                    Detail = Utilities.InputValidator.BuildCollectionNameConflictDetail(convertedFormattedName, Utilities.NameFormatter.FormatPlaylistName(conversionDuplicate.Name)),
                    Status = StatusCodes.Status400BadRequest
                });
            }
            
            // Save-first approach: persist new collection before deleting old playlist
            try
            {
                // Save as collection
                await collectionStore.SaveAsync(collectionDto).ConfigureAwait(false);
                Services.Shared.AutoRefreshService.Instance?.UpdateCollectionInCache(collectionDto);
                SmartList.ClearRuleCache(_logger);
                
                _logger.LogInformation("User {UserId} saved new collection '{Name}', now deleting old playlist", userId, collectionDto.Name);
            }
            catch (Exception saveEx)
            {
                _logger.LogError(saveEx, "Failed to save collection during playlist→collection conversion for user {UserId}, list '{Name}'. Original playlist preserved.", 
                    userId.ToString(), collectionDto.Name);
                return StatusCode(StatusCodes.Status500InternalServerError, new { error = "Failed to save collection. Original playlist was not modified." });
            }
            
            // Delete old Jellyfin playlists
            // Note: We don't call playlistStore.DeleteAsync() because SaveAsync already overwrote the config file
            // (both stores use the same folder structure: /smartlists/{guid}/config.json)
            try
            {
                await _playlistService.DeleteAllJellyfinPlaylistsForUsersAsync(existingPlaylist).ConfigureAwait(false);
            }
            catch (Exception deleteEx)
            {
                // Log but don't fail - the conversion itself succeeded, just cleanup of old Jellyfin playlists failed
                _logger.LogWarning(deleteEx, "Failed to delete old Jellyfin playlists during conversion for user {UserId}, list '{Name}'. Collection was created successfully.",
                    userId.ToString(), collectionDto.Name);
            }

            // Always remove from playlist cache - the smart list is now a collection regardless of Jellyfin cleanup status
            Services.Shared.AutoRefreshService.Instance?.RemovePlaylistFromCache(guidId.ToString("D"));

            // Enqueue refresh if enabled
            if (collectionDto.Enabled)
            {
                try
                {
                    EnqueueRefreshOperation(collectionDto.Id, collectionDto.Name, collectionDto.Type, collectionDto, normalizedUserId);
                }
                catch (Exception enqueueEx)
                {
                    _logger.LogWarning(enqueueEx, "Failed to enqueue refresh for converted collection '{Name}', but conversion succeeded", collectionDto.Name);
                }
            }
            
            _logger.LogInformation("User {UserId} successfully converted playlist to collection '{Name}'", userId, collectionDto.Name);
            return Ok(collectionDto);
        }

        /// <summary>
        /// Converts a collection to a playlist, handling validation, save, delete, and rollback operations.
        /// </summary>
        /// <param name="list">The updated list DTO from the client.</param>
        /// <param name="existingCollection">The existing collection to convert.</param>
        /// <param name="id">The list ID.</param>
        /// <param name="guidId">The parsed Guid ID.</param>
        /// <param name="userId">The current user ID.</param>
        /// <param name="normalizedUserId">The normalized user ID.</param>
        /// <returns>ActionResult with the converted playlist or error.</returns>
        private async Task<ActionResult<SmartListDto>> ConvertCollectionToPlaylistAsync(
            SmartListDto list,
            SmartCollectionDto existingCollection,
            string id,
            Guid guidId,
            Guid userId,
            string normalizedUserId)
        {
            _logger.LogInformation("User {UserId} converting collection '{Name}' to playlist", userId, existingCollection.Name);
            
            // Convert to playlist DTO
            var playlistDto = list as SmartPlaylistDto ?? DtoMapper.ToPlaylistDto(list);
            playlistDto.Id = id;
            playlistDto.FileName = existingCollection.FileName;
            playlistDto.JellyfinPlaylistId = null;
            playlistDto.Type = Core.Enums.SmartListType.Playlist;
            
            // Set up UserPlaylists for current user
            playlistDto.UserPlaylists =
            [
                new SmartPlaylistDto.UserPlaylistMapping
                {
                    UserId = normalizedUserId,
                    JellyfinPlaylistId = null
                }
            ];
            playlistDto.UserId = normalizedUserId; // For backwards compatibility
            playlistDto.ListedUsersCanManage = false; // A new playlist; only the admin page decides it
            
            // Preserve original creation timestamp
            if (existingCollection.DateCreated.HasValue)
            {
                playlistDto.DateCreated = existingCollection.DateCreated;
            }

            // Preserve existing CustomImages (images are managed separately via upload/delete endpoints)
            if (existingCollection.CustomImages != null && existingCollection.CustomImages.Count > 0)
            {
                playlistDto.CustomImages = new Dictionary<string, string>(existingCollection.CustomImages);
            }

            // Preserve creator information
            if (string.IsNullOrEmpty(playlistDto.CreatedByUserId) && !string.IsNullOrEmpty(existingCollection.CreatedByUserId))
            {
                playlistDto.CreatedByUserId = existingCollection.CreatedByUserId;
            }

            // Validate the playlist
            var playlistConversionValidationResult = ValidateSmartList(playlistDto);
            if (!playlistConversionValidationResult.IsValid)
            {
                _logger.LogWarning("Validation failed for user {UserId} converting collection to playlist '{Name}': {Error}", 
                    userId, playlistDto.Name, playlistConversionValidationResult.ErrorMessage);
                return BadRequest(new { error = playlistConversionValidationResult.ErrorMessage });
            }
            
            var playlistStore = _playlistStore;
            var collectionStore = _collectionStore;
            
            // Save-first approach: persist new playlist before deleting old collection
            try
            {
                // Save as playlist
                await playlistStore.SaveAsync(playlistDto).ConfigureAwait(false);
                Services.Shared.AutoRefreshService.Instance?.UpdatePlaylistInCache(playlistDto);
                SmartList.ClearRuleCache(_logger);
                
                _logger.LogInformation("User {UserId} saved new playlist '{Name}', now deleting old collection", userId, playlistDto.Name);
            }
            catch (Exception saveEx)
            {
                _logger.LogError(saveEx, "Failed to save playlist during collection→playlist conversion for user {UserId}, list '{Name}'. Original collection preserved.", 
                    userId.ToString(), playlistDto.Name);
                return StatusCode(StatusCodes.Status500InternalServerError, new { error = "Failed to save playlist. Original collection was not modified." });
            }
            
            // Delete old Jellyfin collection
            // Note: We don't call collectionStore.DeleteAsync() because SaveAsync already overwrote the config file
            // (both stores use the same folder structure: /smartlists/{guid}/config.json)
            try
            {
                await _collectionService.DeleteAsync(existingCollection).ConfigureAwait(false);
            }
            catch (Exception deleteEx)
            {
                // Log but don't fail - the conversion itself succeeded, just cleanup of old Jellyfin collection failed
                _logger.LogWarning(deleteEx, "Failed to delete old Jellyfin collection during conversion for user {UserId}, list '{Name}'. Playlist was created successfully.",
                    userId.ToString(), playlistDto.Name);
            }

            // Always remove from collection cache - the smart list is now a playlist regardless of Jellyfin cleanup status
            Services.Shared.AutoRefreshService.Instance?.RemoveCollectionFromCache(guidId.ToString("D"));

            // Enqueue refresh if enabled
            if (playlistDto.Enabled)
            {
                try
                {
                    EnqueueRefreshOperation(playlistDto.Id, playlistDto.Name, playlistDto.Type, playlistDto, normalizedUserId);
                }
                catch (Exception enqueueEx)
                {
                    _logger.LogWarning(enqueueEx, "Failed to enqueue refresh for converted playlist '{Name}', but conversion succeeded", playlistDto.Name);
                }
            }
            
            _logger.LogInformation("User {UserId} successfully converted collection to playlist '{Name}'", userId, playlistDto.Name);
            return Ok(playlistDto);
        }

        /// <summary>
        /// Helper method to enqueue a refresh operation for a list.
        /// </summary>
        private void EnqueueRefreshOperation(string? listId, string listName, Core.Enums.SmartListType listType, SmartListDto? listData, string? userId)
        {
            // Ensure listId is never null by generating a fallback
            var effectiveListId = listId ?? $"{userId ?? "unknown"}-{listName ?? "Unknown"}-{Guid.NewGuid()}";
            
            var queueItem = new RefreshQueueItem
            {
                ListId = effectiveListId,
                ListName = listName ?? "Unknown",
                ListType = listType,
                OperationType = RefreshOperationType.Refresh,
                ListData = listData,
                UserId = userId,
                TriggerType = RefreshTriggerType.Manual,
                QueuedAt = DateTime.UtcNow
            };

            _refreshQueueService.EnqueueOperation(queueItem);
        }

        /// <summary>
        /// Uploads an image for a smart list owned by the current user.
        /// </summary>
        /// <param name="id">The smart list ID.</param>
        /// <param name="file">The image file.</param>
        /// <param name="imageType">The image type (Primary, Backdrop, Banner, etc.).</param>
        /// <returns>The uploaded image info.</returns>
        [HttpPost("{id}/images")]
        [Consumes("multipart/form-data")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        // 'file' is a bare IFormFile on purpose — [FromForm] on it breaks OpenAPI generation
        // server-wide. [FromForm] on the plain string below is fine.
        public async Task<ActionResult<SmartListImageDto>> UploadImage(
            [FromRoute, Required] string id,
            IFormFile file,
            [FromForm, Required] string imageType)
        {
            if (file == null || file.Length == 0)
            {
                return BadRequest(new { message = "No file uploaded" });
            }

            if (!SmartListImageService.ValidImageTypes.Contains(imageType))
            {
                return BadRequest(new { message = $"Invalid image type: {imageType}. Valid types: {string.Join(", ", SmartListImageService.ValidImageTypes)}" });
            }

            if (!Guid.TryParse(id, out var guidId))
            {
                return BadRequest(new { message = "Invalid smart list ID format" });
            }

            // Normalize ID to dashed format for consistent image folder operations
            var normalizedId = guidId.ToString("D");

            try
            {
                var userId = GetCurrentUserId();
                var normalizedUserId = userId.ToString("N");

                // Find the smart list and verify ownership
                var playlist = await _playlistStore.GetByIdAsync(guidId);
                SmartCollectionDto? collection = null;

                if (playlist != null)
                {
                    // Verify user owns this playlist
                    if (!IsUserInPlaylist(playlist, normalizedUserId))
                    {
                        return Forbid();
                    }
                }
                else
                {
                    // Try collection
                    collection = await _collectionStore.GetByIdAsync(guidId);
                    if (collection == null)
                    {
                        return NotFound(new { message = "Smart list not found" });
                    }

                    // Verify user owns this collection
                    if (collection.UserId == null || !Guid.TryParse(collection.UserId, out var cUserId) || cUserId != userId)
                    {
                        return Forbid();
                    }

                    // Enforce collection management permission
                    if (!CanUserManageCollections())
                    {
                        return StatusCode(StatusCodes.Status403Forbidden, new
                        {
                            message = "You do not have permission to manage collections. Contact your administrator to grant the 'Allow this user to manage collections' permission."
                        });
                    }
                }

                // Validate the image
                var validation = SmartListImageService.ValidateImage(file.FileName, file.Length, file.ContentType);
                if (!validation.IsValid)
                {
                    return BadRequest(new { message = validation.ErrorMessage });
                }

                // Save the image using normalized ID
                await using var stream = file.OpenReadStream();
                var fileName = await _imageService.SaveImageAsync(normalizedId, imageType, stream, file.FileName);

                // Record the image on the latest stored copy: writing the file took a moment, and saving the
                // copy loaded before it would overwrite whatever was saved in the meantime
                if (playlist != null)
                {
                    var savedPlaylist = await _playlistStore.UpdateAsync(guidId, latest => latest.SetCustomImage(imageType, fileName));
                    if (savedPlaylist == null)
                    {
                        return NotFound(new { message = "Smart list not found" });
                    }

                    Services.Shared.AutoRefreshService.Instance?.UpdatePlaylistInCache(savedPlaylist);

                    // Enqueue a refresh to apply the custom image to the Jellyfin playlist
                    EnqueueRefreshOperation(normalizedId, savedPlaylist.Name, SmartListType.Playlist, savedPlaylist, normalizedUserId);
                }
                else
                {
                    var savedCollection = await _collectionStore.UpdateAsync(guidId, latest => latest.SetCustomImage(imageType, fileName));
                    if (savedCollection == null)
                    {
                        return NotFound(new { message = "Smart list not found" });
                    }

                    Services.Shared.AutoRefreshService.Instance?.UpdateCollectionInCache(savedCollection);

                    // Enqueue a refresh to apply the custom image to the Jellyfin collection
                    EnqueueRefreshOperation(normalizedId, savedCollection.Name, SmartListType.Collection, savedCollection, normalizedUserId);
                }

                _logger.LogInformation("User {UserId} uploaded {ImageType} image for smart list {SmartListId}, queued refresh to apply", userId, imageType, normalizedId);

                return Ok(new SmartListImageDto
                {
                    ImageType = imageType,
                    FileName = fileName,
                    ContentType = file.ContentType,
                    FileSize = file.Length
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to upload image for smart list {SmartListId}", id);
                return StatusCode(500, new { message = "Failed to upload image", error = ex.Message });
            }
        }

        /// <summary>
        /// Deletes a specific image for a smart list owned by the current user.
        /// </summary>
        /// <param name="id">The smart list ID.</param>
        /// <param name="imageType">The image type to delete.</param>
        [HttpDelete("{id}/images/{imageType}")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult> DeleteImage(
            [FromRoute, Required] string id,
            [FromRoute, Required] string imageType)
        {
            // Validate imageType to prevent path traversal
            if (!SmartListImageService.ValidImageTypes.Contains(imageType))
            {
                return BadRequest(new { message = $"Invalid image type: {imageType}. Valid types: {string.Join(", ", SmartListImageService.ValidImageTypes)}" });
            }

            if (!Guid.TryParse(id, out var guidId))
            {
                return BadRequest(new { message = "Invalid smart list ID format" });
            }

            // Normalize ID to dashed format for consistent image folder operations
            var normalizedId = guidId.ToString("D");

            try
            {
                var userId = GetCurrentUserId();
                var normalizedUserId = userId.ToString("N");

                // Find the smart list and verify ownership
                var playlist = await _playlistStore.GetByIdAsync(guidId);
                SmartCollectionDto? collection = null;

                if (playlist != null)
                {
                    // Verify user owns this playlist
                    if (!IsUserInPlaylist(playlist, normalizedUserId))
                    {
                        return Forbid();
                    }
                }
                else
                {
                    // Try collection
                    collection = await _collectionStore.GetByIdAsync(guidId);
                    if (collection == null)
                    {
                        return NotFound(new { message = "Smart list not found" });
                    }

                    // Verify user owns this collection
                    if (collection.UserId == null || !Guid.TryParse(collection.UserId, out var cUserId) || cUserId != userId)
                    {
                        return Forbid();
                    }

                    // Enforce collection management permission
                    if (!CanUserManageCollections())
                    {
                        return StatusCode(StatusCodes.Status403Forbidden, new
                        {
                            message = "You do not have permission to manage collections. Contact your administrator to grant the 'Allow this user to manage collections' permission."
                        });
                    }
                }

                // Delete the image file using normalized ID
                await _imageService.DeleteImageAsync(normalizedId, imageType);

                // Also delete from Jellyfin playlist/collection folder
                // This is an explicit delete action, so we should remove the image from Jellyfin too
                // For playlists, we need to delete from ALL user playlists (multi-user format) or the single playlist (legacy format)
                var smartList = (SmartListDto?)playlist ?? collection;
                var jellyfinItemsToUpdate = new List<MediaBrowser.Controller.Entities.BaseItem>();

                if (smartList is SmartPlaylistDto playlistDto)
                {
                    // Check legacy single-user format first
                    if (!string.IsNullOrEmpty(playlistDto.JellyfinPlaylistId) &&
                        Guid.TryParse(playlistDto.JellyfinPlaylistId, out var playlistJellyfinId))
                    {
                        var item = _libraryManager.GetItemById(playlistJellyfinId);
                        if (item != null)
                        {
                            jellyfinItemsToUpdate.Add(item);
                        }
                    }

                    // Check multi-user format (UserPlaylists)
                    if (playlistDto.UserPlaylists != null)
                    {
                        foreach (var userPlaylist in playlistDto.UserPlaylists)
                        {
                            if (!string.IsNullOrEmpty(userPlaylist.JellyfinPlaylistId) &&
                                Guid.TryParse(userPlaylist.JellyfinPlaylistId, out var userJellyfinId))
                            {
                                var item = _libraryManager.GetItemById(userJellyfinId);
                                if (item != null && !jellyfinItemsToUpdate.Contains(item))
                                {
                                    jellyfinItemsToUpdate.Add(item);
                                }
                            }
                        }
                    }
                }
                else if (smartList is SmartCollectionDto collectionDto)
                {
                    if (!string.IsNullOrEmpty(collectionDto.JellyfinCollectionId) &&
                        Guid.TryParse(collectionDto.JellyfinCollectionId, out var collectionJellyfinId))
                    {
                        var item = _libraryManager.GetItemById(collectionJellyfinId);
                        if (item != null)
                        {
                            jellyfinItemsToUpdate.Add(item);
                        }
                    }
                }

                foreach (var jellyfinItem in jellyfinItemsToUpdate)
                {
                    await _imageService.DeleteImageFromJellyfinItemAsync(jellyfinItem, imageType);
                }

                // Update the smart list's CustomImages
                // Forget the image on the latest stored copy, whatever the copy loaded above says: an upload may
                // have recorded it since. A list deleted in the meantime has nothing left to update. The next
                // refresh cleans up orphaned images from Jellyfin.
                if (playlist != null)
                {
                    if (await _playlistStore.UpdateAsync(guidId, latest => latest.RemoveCustomImage(imageType)) is { } savedPlaylist)
                    {
                        Services.Shared.AutoRefreshService.Instance?.UpdatePlaylistInCache(savedPlaylist);
                    }
                }
                else if (await _collectionStore.UpdateAsync(guidId, latest => latest.RemoveCustomImage(imageType)) is { } savedCollection)
                {
                    Services.Shared.AutoRefreshService.Instance?.UpdateCollectionInCache(savedCollection);
                }

                _logger.LogInformation("User {UserId} deleted {ImageType} image for smart list {SmartListId}", userId, imageType, normalizedId);
                return Ok(new { message = $"Image '{imageType}' deleted successfully" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete image for smart list {SmartListId}", normalizedId);
                return StatusCode(500, new { message = "Failed to delete image", error = ex.Message });
            }
        }

        /// <summary>
        /// Gets all images for a smart list owned by the current user.
        /// </summary>
        /// <param name="id">The smart list ID.</param>
        [HttpGet("{id}/images")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<List<SmartListImageDto>>> GetImages([FromRoute, Required] string id)
        {
            if (!Guid.TryParse(id, out var guidId))
            {
                return BadRequest(new { message = "Invalid smart list ID format" });
            }

            // Normalize ID to dashed format for consistent image folder operations
            var normalizedId = guidId.ToString("D");

            try
            {
                var userId = GetCurrentUserId();
                var normalizedUserId = userId.ToString("N");

                // Find the smart list and verify ownership
                var playlist = await _playlistStore.GetByIdAsync(guidId);
                SmartCollectionDto? collection = null;

                if (playlist != null)
                {
                    // Verify user owns this playlist
                    if (!IsUserInPlaylist(playlist, normalizedUserId))
                    {
                        return Forbid();
                    }
                }
                else
                {
                    // Try collection
                    collection = await _collectionStore.GetByIdAsync(guidId);
                    if (collection == null)
                    {
                        return NotFound(new { message = "Smart list not found" });
                    }

                    // Verify user owns this collection
                    if (collection.UserId == null || !Guid.TryParse(collection.UserId, out var cUserId) || cUserId != userId)
                    {
                        return Forbid();
                    }
                }

                var images = _imageService.GetImagesForSmartList(normalizedId);
                var result = images.Select(kvp => new SmartListImageDto
                {
                    ImageType = kvp.Key,
                    FileName = kvp.Value,
                    FileSize = GetImageFileSize(normalizedId, kvp.Key)
                }).ToList();

                return Ok(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get images for smart list {SmartListId}", normalizedId);
                return StatusCode(500, new { message = "Failed to get images", error = ex.Message });
            }
        }

        /// <summary>
        /// Gets a specific image file for a smart list.
        /// Note: This endpoint does not require ownership verification as images are not sensitive.
        /// </summary>
        /// <param name="id">The smart list ID.</param>
        /// <param name="imageType">The image type.</param>
        [HttpGet("{id}/images/{imageType}/file")]
        [AllowAnonymous]
        public ActionResult GetImageFile(
            [FromRoute, Required] string id,
            [FromRoute, Required] string imageType)
        {
            // Validate imageType to prevent path traversal
            if (!SmartListImageService.ValidImageTypes.Contains(imageType))
            {
                return NotFound(new { message = "Image not found" });
            }

            // Normalize ID to dashed format for consistent image folder operations
            if (!Guid.TryParse(id, out var guidId))
            {
                return NotFound(new { message = "Image not found" });
            }
            var normalizedId = guidId.ToString("D");

            var imagePath = _imageService.GetImagePath(normalizedId, imageType);
            if (string.IsNullOrEmpty(imagePath) || !System.IO.File.Exists(imagePath))
            {
                return NotFound(new { message = "Image not found" });
            }

            return PhysicalFile(imagePath, SmartListImageService.PrepareImageResponse(imagePath, Response.Headers));
        }

        /// <summary>
        /// Gets the file size for an image.
        /// </summary>
        private long? GetImageFileSize(string smartListId, string imageType)
        {
            var imagePath = _imageService.GetImagePath(smartListId, imageType);
            if (string.IsNullOrEmpty(imagePath) || !System.IO.File.Exists(imagePath))
            {
                return null;
            }

            return new FileInfo(imagePath).Length;
        }
    }
}
