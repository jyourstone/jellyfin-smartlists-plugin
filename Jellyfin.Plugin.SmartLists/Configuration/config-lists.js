(function (SmartLists) {
    'use strict';

    // Initialize namespace if it doesn't exist
    if (!SmartLists) {
        window.SmartLists = {};
        SmartLists = window.SmartLists;
    }

    // Cache for user ID to name lookups
    var userNameCache = new Map();

    // Helper function to normalize user IDs for consistent cache keys
    // Removes dashes and converts to lowercase for GUID comparison
    var normalizeUserId = function (userId) {
        if (!userId || typeof userId !== 'string') {
            return '';
        }
        return userId.replace(/-/g, '').toLowerCase();
    };

    SmartLists.getFilteredRandomGroupFields = function (page) {
        var selectedMediaTypes = SmartLists.getSelectedMediaTypes(page);
        return (SmartLists.RANDOM_GROUP_FIELDS || []).filter(function (field) {
            if (!field.mediaTypes) return true;
            if (!selectedMediaTypes || selectedMediaTypes.length === 0) return true;
            for (var i = 0; i < field.mediaTypes.length; i++) {
                if (selectedMediaTypes.indexOf(field.mediaTypes[i]) !== -1) return true;
            }
            return false;
        });
    };

    SmartLists.getRandomGroupFieldLabel = function (fieldValue) {
        var fields = SmartLists.RANDOM_GROUP_FIELDS || [];
        for (var i = 0; i < fields.length; i++) {
            if (fields[i].value === fieldValue) {
                return fields[i].label;
            }
        }
        return fieldValue || '';
    };

    SmartLists.syncRandomGroupSelectionUI = function (page, selectedGroupBy) {
        var enabledCheckbox = page.querySelector('#randomGroupSelectionEnabled');
        var fieldsContainer = page.querySelector('#randomGroupSelectionFields');
        var groupBySelect = page.querySelector('#randomGroupSelectionGroupBy');
        if (!enabledCheckbox || !fieldsContainer || !groupBySelect) return;

        fieldsContainer.style.display = enabledCheckbox.checked ? '' : 'none';

        var currentValue = selectedGroupBy || groupBySelect.value;
        var filteredFields = SmartLists.getFilteredRandomGroupFields(page);
        var options = filteredFields.map(function (field) {
            return {
                value: field.value,
                label: field.label,
                selected: field.value === currentValue
            };
        });

        SmartLists.populateSelectElement(groupBySelect, options);

        var isCurrentValueValid = filteredFields.some(function (field) {
            return field.value === currentValue;
        });
        if (isCurrentValueValid) {
            groupBySelect.value = currentValue;
        } else if (filteredFields.length > 0) {
            groupBySelect.value = filteredFields[0].value;
        }
    };

    SmartLists.collectRandomGroupSelectionFromForm = function (page) {
        var enabled = SmartLists.getElementChecked(page, '#randomGroupSelectionEnabled', false);
        if (!enabled) return null;

        var groupBy = SmartLists.getElementValue(page, '#randomGroupSelectionGroupBy', '');
        // Guard against an incomplete config reaching the server: Random Group Selection
        // is only valid when a non-empty Group By field is selected.
        if (!groupBy) return null;

        var minimumItemsInput = SmartLists.getElementValue(page, '#randomGroupSelectionMinimumItems', '');
        var minimumItems = 0;
        if (minimumItemsInput !== '') {
            var parsedMinimum = parseInt(minimumItemsInput, 10);
            minimumItems = (isNaN(parsedMinimum) || parsedMinimum < 0) ? 0 : parsedMinimum;
        }

        return {
            Enabled: true,
            GroupBy: groupBy,
            MinimumItems: minimumItems
        };
    };

    SmartLists.loadRandomGroupSelectionIntoUI = function (page, playlist) {
        var selection = playlist && playlist.RandomGroupSelection ? playlist.RandomGroupSelection : null;
        var enabled = selection && selection.Enabled === true;

        SmartLists.setElementChecked(page, '#randomGroupSelectionEnabled', enabled);
        SmartLists.setElementValue(page, '#randomGroupSelectionMinimumItems', enabled && selection.MinimumItems ? selection.MinimumItems : '');
        SmartLists.syncRandomGroupSelectionUI(page, enabled ? selection.GroupBy : null);
    };

    SmartLists.formatRandomGroupSelectionDisplay = function (playlist) {
        var selection = playlist && playlist.RandomGroupSelection ? playlist.RandomGroupSelection : null;
        if (!selection || selection.Enabled !== true || !selection.GroupBy) {
            return 'Disabled';
        }

        var text = 'Random ' + SmartLists.getRandomGroupFieldLabel(selection.GroupBy);
        if (selection.MinimumItems && selection.MinimumItems > 0) {
            text += ' (min ' + selection.MinimumItems + ' items)';
        }
        return text;
    };

    SmartLists.formatBumpersDisplay = function (playlist) {
        var bumpers = playlist && playlist.Bumpers ? playlist.Bumpers : null;
        if (!bumpers || !bumpers.ExpressionSets || bumpers.ExpressionSets.length === 0) {
            return 'Disabled';
        }

        var mediaTypeValue = (bumpers.MediaTypes && bumpers.MediaTypes.length > 0) ? bumpers.MediaTypes[0] : '';
        var mediaTypeLabel = mediaTypeValue;
        for (var i = 0; i < SmartLists.mediaTypes.length; i++) {
            if (SmartLists.mediaTypes[i].Value === mediaTypeValue) {
                mediaTypeLabel = SmartLists.mediaTypes[i].Label;
                break;
            }
        }

        var orderLabel = bumpers.BumperOrder === 'ReleaseDate' ? 'Release Date' : (bumpers.BumperOrder || 'Random');
        var interval = (bumpers.Interval && bumpers.Interval > 0) ? bumpers.Interval : 1;
        var ruleGroups = bumpers.ExpressionSets.length;
        return mediaTypeLabel + ' · ' + orderLabel + ' order · every ' +
            interval + (interval === 1 ? ' item' : ' items') +
            (bumpers.BreakSize > 1 ? ' · ' + bumpers.BreakSize + ' per break' : '') + ' · ' +
            ruleGroups + (ruleGroups === 1 ? ' rule group' : ' rule groups') +
            (bumpers.AlternateRuleGroups && ruleGroups > 1 ? ' taking turns' : '');
    };

    // ===== USER MANAGEMENT =====
    // Note: loadUsers, loadUsersForRule, and setCurrentUserAsDefault are defined in config-api.js to avoid duplication

    SmartLists.resolveUsername = function (apiClient, playlist) {
        if (!playlist) {
            return Promise.resolve('Unknown User');
        }

        if (playlist.AllUsers) {
            return Promise.resolve('All users');
        }

        // Check for multi-user playlists (UserPlaylists array)
        if (playlist.UserPlaylists && playlist.UserPlaylists.length > 0) {
            // Resolve all user IDs to names
            const userIds = playlist.UserPlaylists.map(function (up) { return up.UserId; });
            const namePromises = userIds.map(function (userId) {
                return SmartLists.resolveUserIdToName(apiClient, userId).then(function (name) {
                    return name || 'Unknown User';
                });
            });

            return Promise.all(namePromises).then(function (names) {
                // Return comma-separated names without count
                if (names.length > 0) {
                    return names.join(', ');
                } else {
                    return 'Unknown User';
                }
            }).catch(function () {
                return 'Unknown User';
            });
        }

        // Fallback to single UserId (backwards compatibility)
        const userId = playlist.UserId;  // User field contains the user ID (as string)
        if (userId && userId !== '' && userId !== '00000000-0000-0000-0000-000000000000') {
            return SmartLists.resolveUserIdToName(apiClient, userId).then(function (name) {
                return name || 'Unknown User';
            });
        }
        return Promise.resolve('Unknown User');
    };

    SmartLists.resolveUserIdToName = function (apiClient, userId) {
        if (!userId || userId === '' || userId === '00000000-0000-0000-0000-000000000000') {
            return Promise.resolve(null);
        }

        // Normalize userId for cache lookup
        const normalizedId = normalizeUserId(userId);

        // Check cache first
        if (userNameCache.has(normalizedId)) {
            const cachedName = userNameCache.get(normalizedId);
            return Promise.resolve(cachedName);
        }

        // For user pages, don't call admin-only /users endpoint
        // Just return a placeholder since users don't need to see other users' names
        if (SmartLists.IS_USER_PAGE) {
            const fallback = 'My Playlists';
            userNameCache.set(normalizedId, fallback);
            return Promise.resolve(fallback);
        }

        // Load all users and build cache if not already loaded
        return apiClient.ajax({
            type: 'GET',
            url: apiClient.getUrl(SmartLists.ENDPOINTS.users),
            contentType: 'application/json'
        }).then(function (response) {
            if (!response.ok) {
                throw new Error('HTTP ' + response.status + ': ' + response.statusText);
            }
            return response.json();
        }).then(function (users) {
            // Build cache from all users
            if (Array.isArray(users)) {
                users.forEach(function (user) {
                    if (user.Id && user.Name) {
                        const normalizedUserId = normalizeUserId(user.Id);
                        userNameCache.set(normalizedUserId, user.Name);
                    }
                });
            }

            // Return the requested user's name or fallback
            const resolvedName = userNameCache.get(normalizedId);
            if (!resolvedName) {
                // User not found, cache the fallback to avoid repeated lookups
                const fallback = 'Unknown User';
                userNameCache.set(normalizedId, fallback);
                return fallback;
            }
            return resolvedName;
        }).catch(function (err) {
            console.error('Error loading users for name resolution:', err);
            const fallback = 'Unknown User';

            // Cache the fallback with normalized ID to avoid repeated failed lookups
            userNameCache.set(normalizedId, fallback);
            return fallback;
        });
    };

    // ===== PLAYLIST CRUD OPERATIONS =====
    SmartLists.initMetadataTagsInput = function (page, tags) {
        const container = page.querySelector('#metadataTagsContainer');
        if (!container || !SmartLists.createTagBasedInput) {
            return;
        }

        container.innerHTML = '';
        container.classList.add('rule-value-container');

        var currentValue = '';
        if (Array.isArray(tags)) {
            currentValue = tags.join(';');
        } else if (typeof tags === 'string') {
            currentValue = tags;
        }

        SmartLists.createTagBasedInput(container, currentValue);
    };

    SmartLists.getMetadataTags = function (page) {
        const container = page.querySelector('#metadataTagsContainer');
        if (!container) {
            return [];
        }

        const hiddenInput = container.querySelector('input[type="hidden"].rule-value-input');
        if (!hiddenInput || !hiddenInput.value) {
            return [];
        }

        const seen = {};
        return hiddenInput.value.split(';').map(function (tag) {
            return tag.trim();
        }).filter(function (tag) {
            if (!tag) {
                return false;
            }

            const key = tag.toLowerCase();
            if (seen[key]) {
                return false;
            }

            seen[key] = true;
            return true;
        });
    };

    SmartLists.createPlaylist = function (page) {
        // Get edit state to determine if we're creating or updating
        const editState = SmartLists.getPageEditState(page);

        // Only scroll to top when creating new playlist (not when updating existing)
        if (!editState.editMode) {
            window.scrollTo({ top: 0, behavior: 'smooth' });
        }

        try {
            const apiClient = SmartLists.getApiClient();
            const playlistName = SmartLists.getElementValue(page, '#playlistName');

            // Get list type to provide appropriate error messages
            const listType = SmartLists.getElementValue(page, '#listType', 'Playlist');
            const isCollection = listType === 'Collection';
            const listTypeName = isCollection ? 'Collection' : 'Playlist';

            if (!playlistName) {
                SmartLists.showNotification(listTypeName + ' name is required.');
                return;
            }

            // Get selected media types early to gate series-only flags
            const selectedMediaTypes = SmartLists.getSelectedMediaTypes(page);
            if (selectedMediaTypes.length === 0) {
                SmartLists.showNotification('At least one media type must be selected.');
                return;
            }

            // Guard for template placeholders: collectRulesFromForm silently drops
            // rules with empty values, so an unfilled template rule would otherwise
            // create a much broader list than the user expects.
            if (page._templatePlaceholderPending) {
                const firstEmptyInput = SmartLists.findFirstEmptyRuleValueInput(page);
                if (firstEmptyInput) {
                    SmartLists.showNotification('This template needs a value - fill in the empty rule value first.');
                    firstEmptyInput.focus();
                    return;
                }
                page._templatePlaceholderPending = false;
            }

            // Collect rules from form using helper function
            const expressionSets = SmartLists.collectRulesFromForm(page);

            // Collect sorting options from the new sort boxes
            const sortOptions = SmartLists.collectSortsFromForm(page);

            const isPublic = SmartLists.getElementChecked(page, '#playlistIsPublic', false);
            const includeExtras = SmartLists.getElementChecked(page, '#playlistIncludeExtras', false);
            // Only meaningful when a container media type is selected; the checkbox is
            // reset whenever the toggle is hidden, so reading it directly is safe
            const matchByMembers = SmartLists.getElementChecked(page, '#matchByMembers', false);
            // Saved as off whenever it can't change the result; the box keeps its tick while hidden
            const matchAlternateVersions = SmartLists.getElementChecked(page, '#matchAlternateVersions', false)
                && SmartLists.isMatchAlternateVersionsApplicable(page);
            const minItemsInput = SmartLists.getElementValue(page, '#playlistMinItems', '');
            const minItems = minItemsInput === '' ? null : parseInt(minItemsInput, 10);
            // Collection-only: the flag is never sent for a playlist regardless of UI state
            const groupIntoCollections = isCollection && SmartLists.getElementChecked(page, '#groupIntoCollections', false);
            const isEnabled = SmartLists.getElementChecked(page, '#playlistIsEnabled', true); // Default to true
            const autoRefreshMode = SmartLists.getElementValue(page, '#autoRefreshMode', 'Never');

            // Collect schedules from the new schedule boxes
            const schedules = SmartLists.collectSchedulesFromForm(page);

            // Collect visibility schedules from the new visibility schedule boxes
            const visibilitySchedules = SmartLists.collectVisibilitySchedulesFromForm(page);

            // Handle maxItems with validation using helper function
            // Empty string means no limit (0), consistent with UI text "Set to 0 for no limit"
            const maxItemsInput = SmartLists.getElementValue(page, '#playlistMaxItems');
            let maxItems;
            if (maxItemsInput === '') {
                maxItems = 0; // Empty = no limit
            } else {
                const parsedValue = parseInt(maxItemsInput, 10);
                maxItems = (isNaN(parsedValue) || parsedValue < 0) ? 0 : parsedValue;
            }

            // Handle maxPlayTimeMinutes with helper function. Playlist-only: the input is hidden
            // for collections, so never send whatever it happens to hold (the server-wide default
            // is seeded into it regardless of list type) - a collection would be silently
            // truncated by a limit its form never showed.
            const maxPlayTimeMinutesInput = SmartLists.getElementValue(page, '#playlistMaxPlayTimeMinutes');
            let maxPlayTimeMinutes;
            if (isCollection || maxPlayTimeMinutesInput === '') {
                maxPlayTimeMinutes = 0;
            } else {
                const parsedValue = parseInt(maxPlayTimeMinutesInput, 10);
                maxPlayTimeMinutes = (isNaN(parsedValue) || parsedValue < 0) ? 0 : parsedValue;
            }

            // Get selected user ID(s) - collections use single select, playlists use multi-select
            let userIds;
            let allUsers = false;
            if (SmartLists.IS_USER_PAGE) {
                // User page: always use the current logged-in user
                const apiClient = SmartLists.getApiClient();
                const currentUserId = apiClient.getCurrentUserId();
                // Normalize user ID (remove hyphens and lowercase)
                userIds = currentUserId ? [normalizeUserId(currentUserId)] : [];
            } else if (isCollection) {
                // Admin page - Collections: single user
                const userId = SmartLists.getElementValue(page, '#playlistUser');
                // Normalize user ID (remove hyphens and lowercase)
                userIds = userId ? [normalizeUserId(userId)] : [];
            } else {
                // Admin page - Playlists: potentially multiple users
                allUsers = SmartLists.isAllUsersSelected ? SmartLists.isAllUsersSelected(page) : false;
                const selectedIds = allUsers ? [] : (SmartLists.getSelectedUserIds ? SmartLists.getSelectedUserIds(page) : []);
                // Normalize all user IDs (remove hyphens and lowercase)
                userIds = selectedIds.map(function(id) { return normalizeUserId(id); });
            }

            if (!allUsers && (!userIds || userIds.length === 0)) {
                SmartLists.showNotification('Please select at least one ' + (isCollection ? 'collection user' : 'playlist user') + '.');
                return;
            }

            // Collections are server-wide and don't have library assignments

            // Collect similarity comparison fields from SimilarTo rules
            const similarityComparisonFields = SmartLists.getListSimilarityComparisonFields(page);

            // Get metadata fields
            var sortTitleVal = SmartLists.getElementValue(page, '#metadataSortTitle');
            var overviewVal = SmartLists.getElementValue(page, '#metadataOverview');
            var tagsVal = SmartLists.getMetadataTags ? SmartLists.getMetadataTags(page) : [];
            var favoriteVal = SmartLists.getElementValue(page, '#metadataFavorite', '');
            var randomGroupSelection = SmartLists.collectRandomGroupSelectionFromForm(page);
            var bumperResult = isCollection ? { valid: true, config: null } : SmartLists.collectBumperConfigFromForm(page);
            if (!bumperResult.valid) {
                SmartLists.showNotification('Bumper rules are incomplete. Complete at least one bumper rule or set the bumper media type to None.');
                return;
            }
            var bumperConfig = bumperResult.config;

            const playlistDto = {
                Type: listType,
                Name: playlistName,
                ExpressionSets: expressionSets,
                Order: { SortOptions: sortOptions },
                Bumpers: bumperConfig,
                Enabled: isEnabled,
                IncludeExtras: includeExtras,
                MatchByMembers: matchByMembers,
                MatchAlternateVersions: matchAlternateVersions,
                GroupIntoCollections: groupIntoCollections,
                MinItems: minItems,
                MediaTypes: selectedMediaTypes,
                MaxItems: maxItems,
                MaxPlayTimeMinutes: maxPlayTimeMinutes,
                AutoRefresh: autoRefreshMode,
                Schedules: schedules.length > 0 ? schedules : [],
                VisibilitySchedules: visibilitySchedules.length > 0 ? visibilitySchedules : []
            };

            // Add metadata fields if set
            if (sortTitleVal) { playlistDto.SortTitle = sortTitleVal; }
            if (overviewVal) { playlistDto.Overview = overviewVal; }
            if (tagsVal.length > 0 || (editState.editMode && page._metadataTagsWasManaged === true)) {
                playlistDto.Tags = tagsVal;
            }
            if (favoriteVal === 'true') {
                playlistDto.Favorite = true;
            } else if (favoriteVal === 'false') {
                playlistDto.Favorite = false;
            }
            if (randomGroupSelection) {
                playlistDto.RandomGroupSelection = randomGroupSelection;
            }

            // Add type-specific fields
            if (isCollection) {
                // Collections: single UserId
                playlistDto.UserId = userIds[0];
                // Collections are server-wide, no library assignment needed
            } else {
                // Playlists: send UserPlaylists array structure
                playlistDto.AllUsers = allUsers;
                playlistDto.UserPlaylists = allUsers ? [] : userIds.map(function (userId) {
                    return {
                        UserId: userId,
                        JellyfinPlaylistId: null  // Backend will populate on creation
                    };
                });
                // Only set Public for single-user playlists (all-user and multi-user playlists are always private)
                playlistDto.Public = (!allUsers && userIds.length === 1) ? isPublic : false;
                // Only for several named users, where the admin form shows it (left out, an edit keeps the stored value)
                if (userIds.length > 1) {
                    playlistDto.ListedUsersCanManage = SmartLists.getElementChecked(page, '#playlistListedUsersCanManage', false);
                }
            }

            // Add similarity comparison fields if specified
            if (similarityComparisonFields) {
                playlistDto.SimilarityComparisonFields = similarityComparisonFields;
            }

            // Add ID if in edit mode (reuse editState from top of function)
            if (editState.editMode && editState.editingPlaylistId) {
                playlistDto.Id = editState.editingPlaylistId;
                // Preserve CreatedByUserId from the existing list when updating
                if (page._editingPlaylistCreatedByUserId) {
                    playlistDto.CreatedByUserId = page._editingPlaylistCreatedByUserId;
                }
            } else {
                // Only set CreatedByUserId when creating a new list (not when updating)
                const currentUserId = apiClient.getCurrentUserId();
                if (currentUserId) {
                    // Normalize user ID by removing hyphens (consistent with UserIds format)
                    playlistDto.CreatedByUserId = currentUserId.replace(/-/g, '');
                }
            }

            const requestType = editState.editMode ? 'PUT' : 'POST';
            
            // Get pending image uploads and deletions before making API call
            var pendingImageUploads = SmartLists.getPendingImageUploads ? SmartLists.getPendingImageUploads(page) : [];
            var hasPendingDeletions = SmartLists.hasPendingImageDeletions ? SmartLists.hasPendingImageDeletions() : false;
            var hasPendingImageOps = pendingImageUploads.length > 0 || hasPendingDeletions;

            // Add skipRefresh parameter when there are pending image operations
            // This defers the refresh until after image ops complete to avoid race conditions
            var urlParams = '';
            if (hasPendingImageOps) {
                urlParams = '?skipRefresh=true';
            }

            const url = editState.editMode ?
                apiClient.getUrl(SmartLists.ENDPOINTS.base + '/' + editState.editingPlaylistId + urlParams) :
                apiClient.getUrl(SmartLists.ENDPOINTS.base + urlParams);

            // Make API call - wait for response before updating UI
            apiClient.ajax({
                type: requestType,
                url: url,
                data: JSON.stringify(playlistDto),
                contentType: 'application/json'
            }).then(function (response) {
                if (!response.ok) {
                    // Try to parse error message from response
                    return response.text().then(function (errorText) {
                        var errorMessage;
                        try {
                            errorMessage = SmartLists.pickErrorText(JSON.parse(errorText))
                                || errorText || 'Unknown error occurred';
                        } catch (e) {
                            errorMessage = errorText || 'Unknown error occurred';
                        }
                        throw new Error(errorMessage);
                    });
                }

                // Parse response to get the created/updated list with its ID
                return response.json().then(function (createdList) {
                    var smartListId = createdList ? createdList.Id : (editState.editMode ? editState.editingPlaylistId : null);
                    var hasImageOps = (smartListId && SmartLists.applyImageDeletions && SmartLists.hasPendingImageDeletions && SmartLists.hasPendingImageDeletions()) ||
                                      (pendingImageUploads.length > 0 && smartListId && SmartLists.uploadImages);

                    if (hasImageOps) {
                        // Run deletions first, then uploads sequentially to avoid race conditions
                        var imageOpsPromise = Promise.resolve();

                        // Apply any pending image deletions first (before uploads)
                        // Pass pendingImageUploads so we skip deleting types that are being replaced
                        if (smartListId && SmartLists.applyImageDeletions) {
                            imageOpsPromise = imageOpsPromise.then(function () {
                                return SmartLists.applyImageDeletions(smartListId, pendingImageUploads);
                            }).catch(function (err) {
                                console.error('Failed to apply image deletions:', err);
                                SmartLists.showNotification('List saved but some image deletions failed.', 'warning');
                            });
                        }

                        // Upload pending images after deletions complete
                        if (pendingImageUploads.length > 0 && smartListId && SmartLists.uploadImages) {
                            imageOpsPromise = imageOpsPromise.then(function () {
                                return SmartLists.uploadImages(smartListId, pendingImageUploads);
                            }).catch(function (err) {
                                console.error('Failed to upload images:', err);
                                SmartLists.showNotification('List saved but some images failed to upload.', 'warning');
                            });
                        }

                        // Wait for all image operations to complete, then trigger a refresh if list is enabled
                        // This ensures the refresh sees the final CustomImages state
                        return imageOpsPromise.then(function () {
                            // Only trigger refresh if the list is enabled
                            var listIsEnabled = createdList ? createdList.Enabled : isEnabled;
                            if (!listIsEnabled) {
                                return createdList;
                            }
                            var apiClient = SmartLists.getApiClient ? SmartLists.getApiClient() : ApiClient;
                            var baseUrl = SmartLists.IS_USER_PAGE ? 'Plugins/SmartLists/User' : 'Plugins/SmartLists';
                            return apiClient.ajax({
                                type: 'POST',
                                url: apiClient.getUrl(baseUrl + '/' + smartListId + '/refresh'),
                                contentType: 'application/json'
                            }).then(function () {
                                return createdList;
                            });
                        });
                    }
                    return createdList;
                }).catch(function () {
                    // If JSON parsing fails, continue without image upload
                    return null;
                });
            }).then(function (createdList) {
                // Success - show success notification first
                var message;
                if (editState.editMode) {
                    message = listTypeName + ' "' + playlistName + '" updated successfully.';
                } else {
                    message = listTypeName + ' "' + playlistName + '" created successfully.';
                }
                SmartLists.showNotification(message, 'success');

                // Only show refresh notification if the list is enabled
                if (isEnabled) {
                    // Then show notification that refresh has started (refresh happens automatically on backend)
                    SmartLists.notifyRefreshQueued(listTypeName, playlistName);
                }

                // Exit edit mode and redirect after successful API call
                if (editState.editMode) {
                    // Exit edit mode silently without showing cancellation message
                    SmartLists.setPageEditState(page, false, null);
                    const editIndicator = page.querySelector('#edit-mode-indicator');
                    if (editIndicator) {
                        editIndicator.style.display = 'none';
                    }
                    const submitBtn = page.querySelector('#submitBtn');
                    if (submitBtn) {
                        const currentListType = SmartLists.getElementValue(page, '#listType', 'Playlist');
                        submitBtn.textContent = 'Create ' + currentListType;
                    }

                    // Restore tab button text
                    const createTabButton = page.querySelector('a[data-tab="create"]');
                    if (createTabButton) {
                        createTabButton.textContent = 'Create List';
                    }

                    // Switch to Manage tab after successful update
                    SmartLists.switchToTab(page, 'manage');
                    window.scrollTo({ top: 0, behavior: 'auto' });
                }

                // Clear form after successful creation/update
                SmartLists.clearForm(page);

                // Reload list to show updated state
                if (SmartLists.loadPlaylistList) {
                    SmartLists.loadPlaylistList(page);
                }
            }).catch(function (err) {
                console.error('Error creating ' + listTypeName.toLowerCase() + ':', err);
                const action = editState.editMode ? 'update' : 'create';

                // Edit mode is only exited in the success handler, so it is still active here and
                // there is nothing to restore. Reloading the stored list would overwrite the form
                // with the saved values and throw away everything the user just typed - so on both
                // create and update the form stays populated and the user can fix and retry.

                // Show error notification
                SmartLists.handleApiError(err, 'Failed to ' + action + ' ' + listTypeName.toLowerCase() + ' ' + playlistName);
            });
        } catch (e) {
            console.error('A synchronous error occurred in createPlaylist:', e);
            SmartLists.showNotification('A critical client-side error occurred: ' + e.message);
        }
    };

    SmartLists.toggleAdvancedOptions = function (page, force) {
        const body = page.querySelector('#advanced-options-body');
        if (!body) {
            return;
        }
        const expand = force !== undefined ? force : body.style.display === 'none';
        body.style.display = expand ? 'block' : 'none';
        const icon = page.querySelector('#advanced-expand-icon');
        if (icon) {
            icon.textContent = expand ? '▼' : '▶';
        }
        const header = page.querySelector('#advanced-options-header');
        if (header) {
            header.setAttribute('aria-expanded', expand ? 'true' : 'false');
        }
    };

    // Value chips (Max Items, auto-refresh) read from the populated form.
    // Shared by the create-mode default summary and the edit/clone summary.
    SmartLists.getAdvancedValueChips = function (page) {
        const parts = [];
        const maxItems = parseInt(SmartLists.getElementValue(page, '#playlistMaxItems', '0'), 10);
        if (!isNaN(maxItems)) {
            parts.push(maxItems > 0 ? maxItems + ' items max' : 'unlimited items');
        }
        const refreshLabels = {
            'Never': 'no auto-refresh',
            'OnLibraryChanges': 'refresh on library changes',
            'OnAllChanges': 'refresh on all changes'
        };
        const refreshValue = SmartLists.getElementValue(page, '#autoRefreshMode', '');
        if (refreshValue) {
            parts.push(refreshLabels[refreshValue] || refreshValue);
        }
        return parts;
    };

    SmartLists.renderAdvancedSummaryFromForm = function (page) {
        // Edit mode owns the summary via syncAdvancedSection; don't let
        // late-arriving async defaults overwrite its chips.
        if (page._editMode) {
            return;
        }
        const summaryEl = page.querySelector('#advanced-summary');
        if (!summaryEl) {
            return;
        }
        summaryEl.textContent = SmartLists.getAdvancedValueChips(page).join(' · ');
    };

    SmartLists.syncAdvancedSection = function (page, playlist) {
        const summaryEl = page.querySelector('#advanced-summary');
        if (!summaryEl || !playlist) {
            return;
        }
        const chips = [];
        if (playlist.Bumpers && playlist.Bumpers.MediaTypes && playlist.Bumpers.MediaTypes.length > 0) {
            chips.push('Bumpers');
        }
        const scheduleCount = (playlist.Schedules || []).length + (playlist.VisibilitySchedules || []).length;
        if (scheduleCount > 0) {
            chips.push(scheduleCount + (scheduleCount === 1 ? ' schedule' : ' schedules'));
        }
        if (playlist.RandomGroupSelection && playlist.RandomGroupSelection.Enabled) {
            chips.push('Random groups');
        }
        if (playlist.MaxPlayTimeMinutes > 0) {
            chips.push('Playtime limit');
        }
        if (playlist.Enabled === false) {
            chips.push('Disabled');
        }
        if (playlist.MinItems > 1) {
            chips.push('Min ' + playlist.MinItems + ' items');
        } else if (playlist.MinItems === 1) {
            chips.push('Hide when empty');
        }
        if (playlist.GroupIntoCollections) {
            chips.push('Group into collections');
        }
        // Off is the default, for old and new playlists; the user page has no switch to show
        if (!SmartLists.IS_USER_PAGE && SmartLists.isSharedPlaylist(playlist) && SmartLists.listedUsersCanManage(playlist)) {
            chips.push('Users can manage');
        }
        if (playlist.SortTitle || playlist.Overview || playlist.Favorite === true || playlist.Favorite === false ||
            (playlist.Tags && playlist.Tags.length > 0)) {
            chips.push('Metadata');
        }
        // Images arrive via a separate async endpoint; count what's in the DOM.
        const imageRows = page.querySelectorAll('#custom-images-container [id^="image-row-"]').length;
        if (imageRows > 0) {
            chips.push(imageRows === 1 ? '1 image' : imageRows + ' images');
        }
        // Feature signals first, then the always-present value chips (Max Items,
        // auto-refresh) read from the populated form, so applied configuration
        // stays visible on the collapsed header in edit/clone mode too.
        summaryEl.textContent = chips.concat(SmartLists.getAdvancedValueChips(page)).join(' · ');
        // Auto-expand only on unambiguous feature signals — value fields have
        // async-loaded defaults, so "non-default" can't be determined reliably.
        if (chips.length > 0) {
            SmartLists.toggleAdvancedOptions(page, true);
        }
    };

    // A playlist for several named users: the only kind "Listed users can manage" applies to
    SmartLists.isSharedPlaylist = function (playlist) {
        return !playlist.AllUsers && Array.isArray(playlist.UserPlaylists) && playlist.UserPlaylists.length > 1;
    };

    // Whether the listed users may manage the playlist from their user page: only when it is
    // true, as the server reads it. A playlist saved before the option existed has no value: off.
    SmartLists.listedUsersCanManage = function (playlist) {
        return playlist.ListedUsersCanManage === true;
    };

    // Shared by editPlaylist and clonePlaylist: stash the list's user selection
    // for the async loadUsers to apply, keeping All Users state authoritative
    SmartLists.stagePendingUserSelection = function (page, playlist, isCollection) {
        if (!isCollection) {
            page._pendingAllUsers = playlist.AllUsers === true;
            // A stale single-select value from a previous collection edit must not
            // leak into handleListTypeChange's edit-mode user transfer
            const userSelect = page.querySelector('#playlistUser');
            if (userSelect) {
                userSelect.value = '';
            }
            if (page._pendingAllUsers) {
                // All-users playlists: don't repopulate individual checkboxes from the
                // expanded UserPlaylists snapshot - it would contradict the All Users state
                page._pendingUserIds = null;
            } else {
                // Playlists can have multiple users
                let userIds = [];
                if (playlist.UserPlaylists && playlist.UserPlaylists.length > 0) {
                    userIds = playlist.UserPlaylists.map(function (up) { return up.UserId; });
                } else if (playlist.UserId) {
                    userIds = [String(playlist.UserId)];
                }
                // Store userIds to set after users are loaded (loadUsers is async)
                page._pendingUserIds = userIds;
            }
        } else {
            page._pendingAllUsers = false;
            // Collections: store the user ID to prevent setCurrentUserAsDefault from overwriting
            if (playlist.UserId) {
                page._pendingCollectionUserId = String(playlist.UserId);
            }
        }
    };

    // Shared by editPlaylist and clonePlaylist: apply the staged selection to the
    // form now if users are already loaded; loadUsers finishes the job otherwise
    SmartLists.applyPendingUserSelection = function (page) {
        const checkboxes = page.querySelectorAll('#userMultiSelectOptions .user-multi-select-checkbox');
        // Sync the All Users checkbox from server truth unconditionally so a stale
        // checked box from a previously viewed all-users playlist can't survive
        if (SmartLists.setAllUsersSelected) {
            SmartLists.setAllUsersSelected(page, page._pendingAllUsers === true);
        }
        if (page._pendingAllUsers) {
            delete page._pendingAllUsers; // Consumed - the checkbox now carries the state
        } else if (checkboxes.length > 0 && page._pendingUserIds) {
            // Users already loaded, set immediately
            if (SmartLists.setSelectedUserIds) {
                SmartLists.setSelectedUserIds(page, page._pendingUserIds);
            }
            page._pendingUserIds = null; // Clear since we set it
        }
    };

    SmartLists.clearForm = function (page) {
        // Only handle form clearing - edit mode management should be done by caller

        // Clear stored edit state values
        delete page._editingPlaylistCreatedByUserId;
        delete page._pendingAllUsers;
        delete page._pendingUserIds;
        delete page._pendingCollectionUserId;
        delete page._metadataTagsWasManaged;
        page._templatePlaceholderPending = false;

        // Reset the template picker so a cleared form doesn't keep a stale selection
        if (SmartLists.resetTemplatePicker) {
            SmartLists.resetTemplatePicker(page);
        }

        SmartLists.setElementValue(page, '#playlistName', '');
        if (SmartLists.setAllUsersSelected) {
            SmartLists.setAllUsersSelected(page, false);
        }

        // Clean up all existing event listeners before clearing rules
        const rulesContainer = page.querySelector('#rules-container');
        if (rulesContainer) {
            const allRules = rulesContainer.querySelectorAll('.rule-row');
            allRules.forEach(function (rule) {
                SmartLists.cleanupRuleEventListeners(rule);
            });

            rulesContainer.innerHTML = '';
        }

        // Reset the bumper section
        SmartLists.populateBumperConfigIntoForm(page, {});

        // Clear media type selections
        SmartLists.setSelectedItems(page, 'mediaTypesMultiSelect', [], 'media-type-multi-select-checkbox', 'Select media types...');
        SmartLists.loadRandomGroupSelectionIntoUI(page, null);

        // Apply all form defaults using shared helper (DRY)
        // Skip loading config on user pages (admin-only endpoint)
        if (!SmartLists.IS_USER_PAGE) {
            const apiClient = SmartLists.getApiClient();
            apiClient.getPluginConfiguration(SmartLists.getPluginId()).then(function (config) {
                if (SmartLists.applyFormDefaults) {
                    SmartLists.applyFormDefaults(page, config);
                }
            }).catch(function () {
                if (SmartLists.applyFallbackDefaults) {
                    SmartLists.applyFallbackDefaults(page);
                }
            });
        } else {
            // User page: use fallback defaults
            if (SmartLists.applyFallbackDefaults) {
                SmartLists.applyFallbackDefaults(page);
            }
        }

        // Create initial logic group with one rule
        SmartLists.createInitialLogicGroup(page);

        // Update button visibility after initial group is created
        SmartLists.updateRuleButtonVisibility(page);

        // Clear metadata fields
        SmartLists.setElementValue(page, '#metadataSortTitle', '');
        SmartLists.setElementValue(page, '#metadataOverview', '');
        SmartLists.setElementValue(page, '#metadataFavorite', '');
        if (SmartLists.initMetadataTagsInput) {
            SmartLists.initMetadataTagsInput(page, []);
        }

        // Clear custom images container
        if (SmartLists.initCustomImagesContainer) {
            SmartLists.initCustomImagesContainer(page);
        }

        // Reset the Advanced options fold to collapsed
        if (SmartLists.toggleAdvancedOptions) {
            SmartLists.toggleAdvancedOptions(page, false);
        }
    };

    // Shared by the createPlaylist placeholder guard and useTemplate's focus
    // step: first VISIBLE empty rule value input (rules + bumper rules).
    // Hidden inputs (collapsed bumper section, tag-editor internals) are
    // skipped - an invisible empty value must not block saving or take focus.
    SmartLists.findFirstEmptyRuleValueInput = function (page) {
        const inputs = page.querySelectorAll('#rules-container .rule-value-input, #bumper-rules-container .rule-value-input');
        for (let i = 0; i < inputs.length; i++) {
            if (!inputs[i].value && inputs[i].offsetParent !== null) {
                return inputs[i];
            }
        }
        return null;
    };

    // Shared DTO -> create-form population engine used by edit, clone, and
    // template flows. opts: { editMode, playlistId, name }.
    SmartLists.populateFormFromDto = function (page, playlist, opts) {
        opts = opts || {};
        const editMode = opts.editMode === true;
        const listType = playlist.Type || 'Playlist';
        const isCollection = listType === 'Collection';

        // Any repopulation invalidates a pending template placeholder hint
        // (useTemplate re-sets the flag after calling this)
        page._templatePlaceholderPending = false;

        if (editMode && playlist.CreatedByUserId) {
            // Store CreatedByUserId to preserve it during updates
            page._editingPlaylistCreatedByUserId = playlist.CreatedByUserId;
        }

        // Extract userIds BEFORE calling handleListTypeChange (which triggers loadUsers)
        // This ensures pendingUserIds is set before loadUsers checks for it.
        // Template dtos carry no user fields: leave the current owner selection
        // alone instead of staging an empty one (which would wipe it).
        const hasUserInfo = playlist.AllUsers !== undefined || playlist.UserPlaylists !== undefined || playlist.UserId !== undefined;
        if (hasUserInfo) {
            SmartLists.stagePendingUserSelection(page, playlist, isCollection);
        } else {
            delete page._pendingAllUsers;
            delete page._pendingUserIds;
            delete page._pendingCollectionUserId;
        }

        // Set playlist name FIRST (before switchToTab) to prevent populateFormDefaults from being called
        // switchToTab checks if name is empty and calls populateFormDefaults if so, which would regenerate checkboxes
        SmartLists.setElementValue(page, '#playlistName', opts.name !== undefined ? opts.name : (playlist.Name || ''));

        // Switch to Create tab
        SmartLists.switchToTab(page, 'create');

        // Clear any existing edit state (edit mode is set after population below)
        SmartLists.setPageEditState(page, false, null);

        // Set list type
        SmartLists.setElementValue(page, '#listType', listType);

        // Set flag to prevent media type change handlers from interfering during population
        page._skipMediaTypeChangeHandlers = true;

        // Trigger type change handler to show/hide fields
        SmartLists.handleListTypeChange(page);

        // handleListTypeChange clears the flag when it regenerates the media
        // type checkboxes - re-assert it for the rest of the population
        page._skipMediaTypeChangeHandlers = true;

        // Only set public for playlists
        if (!isCollection) {
            SmartLists.setElementChecked(page, '#playlistIsPublic', playlist.Public || false);
            // A playlist for several users is never public. The admin page hides the checkbox by the user
            // selection; the user page has none, so it shows or hides it (and its heading) here, for every list.
            // Only while such a playlist is edited: a copy of one belongs to the user alone
            if (SmartLists.IS_USER_PAGE) {
                const shared = editMode && SmartLists.isSharedPlaylist(playlist);
                ['#sharingSectionTitle', '#publicCheckboxContainer'].forEach(function (selector) {
                    const element = page.querySelector(selector);
                    if (element) {
                        element.style.display = shared ? 'none' : '';
                    }
                });
            }
        }
        // A saved list's value, as the server reads it, and unticked for a collection, so converting it to a
        // playlist does not send the previous list's tick. A template has no users and leaves the switch as it
        // is, like the users it goes with (the admin page only: the user page has no switch)
        if (hasUserInfo) {
            SmartLists.setElementChecked(page, '#playlistListedUsersCanManage', !isCollection && SmartLists.listedUsersCanManage(playlist));
        }

        SmartLists.setElementChecked(page, '#playlistIsEnabled', playlist.Enabled !== false); // Default to true for backward compatibility
        SmartLists.setElementChecked(page, '#playlistIncludeExtras', playlist.IncludeExtras || false);
        SmartLists.setElementChecked(page, '#matchByMembers', playlist.MatchByMembers || false);
        SmartLists.setElementChecked(page, '#matchAlternateVersions', playlist.MatchAlternateVersions || false);
        SmartLists.setElementChecked(page, '#groupIntoCollections', playlist.GroupIntoCollections || false);
        SmartLists.setElementValue(page, '#playlistMinItems', playlist.MinItems !== undefined && playlist.MinItems !== null ? playlist.MinItems : '');

        // Handle AutoRefresh with backward compatibility
        const autoRefreshValue = playlist.AutoRefresh !== undefined ? playlist.AutoRefresh : 'Never';
        const autoRefreshElement = page.querySelector('#autoRefreshMode');
        if (autoRefreshElement) {
            autoRefreshElement.value = autoRefreshValue;
        }

        // Handle schedule settings with backward compatibility
        SmartLists.loadSchedulesIntoUI(page, playlist);

        // Handle visibility schedule settings
        SmartLists.loadVisibilitySchedulesIntoUI(page, playlist);

        SmartLists.loadRandomGroupSelectionIntoUI(page, playlist);

        // Handle MaxItems with backward compatibility
        // Default to 0 (unlimited) for lists that didn't have this setting
        const maxItemsValue = (playlist.MaxItems !== undefined && playlist.MaxItems !== null) ? playlist.MaxItems : 0;
        const maxItemsElement = page.querySelector('#playlistMaxItems');
        if (maxItemsElement) {
            maxItemsElement.value = maxItemsValue;
        } else {
            console.warn('Max Items element not found when trying to populate form');
        }

        // Handle MaxPlayTimeMinutes with backward compatibility
        const maxPlayTimeMinutesValue = (playlist.MaxPlayTimeMinutes !== undefined && playlist.MaxPlayTimeMinutes !== null) ? playlist.MaxPlayTimeMinutes : 0;
        const maxPlayTimeMinutesElement = page.querySelector('#playlistMaxPlayTimeMinutes');
        if (maxPlayTimeMinutesElement) {
            maxPlayTimeMinutesElement.value = maxPlayTimeMinutesValue;
        } else {
            console.warn('Max Playtime Minutes element not found when trying to populate form');
        }

        // Set media types
        if (playlist.MediaTypes && playlist.MediaTypes.length > 0) {
            SmartLists.setSelectedItems(page, 'mediaTypesMultiSelect', playlist.MediaTypes, 'media-type-multi-select-checkbox', 'Select media types...');
        } else {
            SmartLists.setSelectedItems(page, 'mediaTypesMultiSelect', [], 'media-type-multi-select-checkbox', 'Select media types...');
        }

        // Update Include Extras visibility based on loaded media types
        if (SmartLists.updateIncludeExtrasVisibility) {
            SmartLists.updateIncludeExtrasVisibility(page);
        }

        // Update Match by members toggle visibility based on loaded media types
        if (SmartLists.updateMatchByMembersVisibility) {
            SmartLists.updateMatchByMembersVisibility(page);
        }
        SmartLists.loadRandomGroupSelectionIntoUI(page, playlist);

        // Set the list owner (for both playlists and collections); skipped when
        // the dto carries no user info (templates) so the existing selection stays
        if (hasUserInfo) {
            if (isCollection) {
                // Collections always have single user
                const userIdString = playlist.UserId ? String(playlist.UserId) : null;
                if (userIdString) {
                    SmartLists.setUserIdValueWithRetry(page, userIdString);
                }
            } else {
                // Playlists can have multiple users; selection was staged above
                SmartLists.applyPendingUserSelection(page);
                // If checkboxes don't exist yet, loadUsers will set them when it finishes
            }
        }

        // Clear existing rules (applies to both playlists and collections)
        const rulesContainer = page.querySelector('#rules-container');
        if (rulesContainer) {
            rulesContainer.innerHTML = '';
        }

        // Clear stale similarity-field context from any previous population
        page._editingPlaylistSimilarityFields = null;
        page._cloningPlaylistSimilarityFields = null;

        // Populate logic groups and rules
        if (playlist.ExpressionSets && playlist.ExpressionSets.length > 0 &&
            playlist.ExpressionSets.some(function (es) { return es.Expressions && es.Expressions.length > 0; })) {
            playlist.ExpressionSets.forEach(function (expressionSet, groupIndex) {
                const logicGroup = groupIndex === 0 ? SmartLists.createInitialLogicGroup(page) : SmartLists.addNewLogicGroup(page);

                // Store similarity comparison fields on the mode-specific page key
                // so cloneRule's freshly staged _cloningPlaylistSimilarityFields is
                // not shadowed in clone/template flows (populateRuleRow reads the
                // editing key first, config-rules.js)
                if (editMode) {
                    page._editingPlaylistSimilarityFields = playlist.SimilarityComparisonFields;
                } else {
                    page._cloningPlaylistSimilarityFields = playlist.SimilarityComparisonFields;
                }

                // Populate rules and per-group MaxItems into this logic group
                SmartLists.populateLogicGroupExpressions(page, logicGroup, expressionSet);
            });
        } else {
            // No rules exist - create an initial logic group with a placeholder rule
            SmartLists.createInitialLogicGroup(page);
        }

        // Clear and populate bumper rules
        SmartLists.populateBumperConfigIntoForm(page, playlist);

        // Set sort options AFTER rules are populated so hasSimilarToRuleInForm() can detect them
        SmartLists.loadSortOptionsIntoUI(page, playlist);
        // Update sort options visibility based on populated rules
        SmartLists.updateAllSortOptionsVisibility(page);

        // Update field selects first, then per-field options visibility based on selected media types
        SmartLists.updateAllFieldSelects(page);
        SmartLists.updateMatchAlternateVersionsVisibility(page);
        SmartLists.updateAllTagsOptionsVisibility(page);
        SmartLists.updateAllStudiosOptionsVisibility(page);
        SmartLists.updateAllGenresOptionsVisibility(page);
        SmartLists.updateAllIsFavoriteOptionsVisibility(page);
        SmartLists.updateAllAudioLanguagesOptionsVisibility(page);
        SmartLists.updateAllCollectionsOptionsVisibility(page);
        SmartLists.updateAllNextUnwatchedOptionsVisibility(page);

        // Update button visibility
        SmartLists.updateRuleButtonVisibility(page);

        // Clear flag to re-enable change event handlers
        page._skipMediaTypeChangeHandlers = false;

        // Clear any pending media type update timers just in case
        if (page._mediaTypeUpdateTimer) {
            clearTimeout(page._mediaTypeUpdateTimer);
            page._mediaTypeUpdateTimer = null;
        }

        if (editMode) {
            // Set edit mode state
            SmartLists.setPageEditState(page, true, opts.playlistId);

            // Update UI to show edit mode
            const editIndicator = page.querySelector('#edit-mode-indicator');
            if (editIndicator) {
                editIndicator.style.display = 'flex';
            }
            // Templates create new lists - hide the picker while editing so
            // "Use" can't silently abandon the in-progress edit
            const templatePickerEdit = page.querySelector('#templatePickerContainer');
            if (templatePickerEdit) {
                templatePickerEdit.style.display = 'none';
            }
            const submitBtn = page.querySelector('#submitBtn');
            if (submitBtn) {
                const currentListType = SmartLists.getElementValue(page, '#listType', 'Playlist');
                submitBtn.textContent = 'Update ' + currentListType;
            }

            // Update tab button text
            const createTabButton = page.querySelector('a[data-tab="create"]');
            if (createTabButton) {
                createTabButton.textContent = 'Edit List';
            }
        } else {
            // Reset any stale edit-mode UI (e.g. a template applied, or a list
            // cloned, while the form was in edit mode)
            const editIndicator = page.querySelector('#edit-mode-indicator');
            if (editIndicator) {
                editIndicator.style.display = 'none';
            }
            const submitBtn = page.querySelector('#submitBtn');
            if (submitBtn) {
                submitBtn.textContent = 'Create ' + listType;
            }
            const createTabButton = page.querySelector('a[data-tab="create"]');
            if (createTabButton) {
                createTabButton.textContent = 'Create List';
            }
            // Restore the template picker hidden by a previous edit session
            const templatePicker = page.querySelector('#templatePickerContainer');
            if (templatePicker) {
                templatePicker.style.display = '';
            }
            // Drop image rows and pending image ops from an abandoned edit
            // session so they can't be applied to the newly created list
            if (SmartLists.initCustomImagesContainer) {
                SmartLists.initCustomImagesContainer(page);
            }
        }

        // Populate metadata fields
        SmartLists.setElementValue(page, '#metadataSortTitle', playlist.SortTitle || '');
        SmartLists.setElementValue(page, '#metadataOverview', playlist.Overview || '');
        SmartLists.setElementValue(page, '#metadataFavorite', playlist.Favorite === true ? 'true' : (playlist.Favorite === false ? 'false' : ''));
        page._metadataTagsWasManaged = playlist.Tags !== undefined && playlist.Tags !== null;
        if (SmartLists.initMetadataTagsInput) {
            SmartLists.initMetadataTagsInput(page, playlist.Tags || []);
        }

        if (editMode) {
            // Load existing images for this list, then re-sync the
            // Advanced fold so an images-only list still expands.
            if (SmartLists.loadExistingImages) {
                SmartLists.loadExistingImages(page, opts.playlistId).then(function () {
                    SmartLists.syncAdvancedSection(page, playlist);
                });
            }
        }

        // Chips + auto-expand from the populated config (images re-sync above in edit mode)
        SmartLists.syncAdvancedSection(page, playlist);
    };

    SmartLists.editPlaylist = function (page, playlistId) {
        const apiClient = SmartLists.getApiClient();
        Dashboard.showLoadingMsg();

        // Always scroll to top when entering edit mode (auto for instant behavior)
        window.scrollTo({ top: 0, behavior: 'auto' });

        apiClient.ajax({
            type: 'GET',
            url: apiClient.getUrl(SmartLists.ENDPOINTS.base + '/' + playlistId),
            contentType: 'application/json'
        }).then(function (response) {
            if (!response.ok) {
                throw new Error('HTTP ' + response.status + ': ' + response.statusText);
            }
            return response.json();
        }).then(function (playlist) {
            Dashboard.hideLoadingMsg();

            if (!playlist) {
                SmartLists.showNotification('No playlist data received from server.');
                return;
            }

            try {
                SmartLists.populateFormFromDto(page, playlist, { editMode: true, playlistId: playlistId });
            } catch (formError) {
                console.error('Error populating form for edit:', formError);
                SmartLists.showNotification('Error loading playlist data for editing: ' + formError.message);
            }
        }).catch(function (err) {
            Dashboard.hideLoadingMsg();
            console.error('Error loading playlist for edit:', err);
            SmartLists.handleApiError(err, 'Failed to load playlist for editing');
        });
    };

    SmartLists.clonePlaylist = function (page, playlistId, playlistName) {
        const apiClient = SmartLists.getApiClient();
        Dashboard.showLoadingMsg();

        // Always scroll to top when entering clone mode (auto for instant behavior)
        window.scrollTo({ top: 0, behavior: 'auto' });

        apiClient.ajax({
            type: 'GET',
            url: apiClient.getUrl(SmartLists.ENDPOINTS.base + '/' + playlistId),
            contentType: 'application/json'
        }).then(function (response) {
            if (!response.ok) {
                throw new Error('HTTP ' + response.status + ': ' + response.statusText);
            }
            return response.json();
        }).then(function (playlist) {
            Dashboard.hideLoadingMsg();

            if (!playlist) {
                SmartLists.showNotification('No playlist data received from server.');
                return;
            }

            try {
                SmartLists.populateFormFromDto(page, playlist, { name: (playlist.Name || '') + ' (Copy)' });

                // Show success message
                SmartLists.showNotification('List "' + playlistName + '" cloned successfully! You can now modify and create the new list.', 'success');
            } catch (formError) {
                console.error('Error populating form for clone:', formError);
                SmartLists.showNotification('Error loading list data for cloning: ' + formError.message);
            }
        }).catch(function (err) {
            Dashboard.hideLoadingMsg();
            console.error('Error loading list for clone:', err);
            SmartLists.handleApiError(err, 'Failed to load list for cloning');
        });
    };

    SmartLists.cancelEdit = function (page) {
        SmartLists.setPageEditState(page, false, null);

        // Update UI to show create mode
        const editIndicator = page.querySelector('#edit-mode-indicator');
        if (editIndicator) {
            editIndicator.style.display = 'none';
        }
        const submitBtn = page.querySelector('#submitBtn');
        if (submitBtn) {
            submitBtn.textContent = 'Create List';
        }

        // Restore tab button text
        const createTabButton = page.querySelector('a[data-tab="create"]');
        if (createTabButton) {
            createTabButton.textContent = 'Create List';
        }

        // Clear form
        SmartLists.clearForm(page);

        // Switch to Manage tab after canceling edit
        SmartLists.switchToTab(page, 'manage');
        window.scrollTo({ top: 0, behavior: 'auto' });

        SmartLists.showNotification('Edit mode cancelled.', 'success');
    };

    SmartLists.notifyRefreshQueued = function (listTypeName, playlistName) {
        // Show single notification with status page link (or simple message for user pages)
        var statusLink = SmartLists.createStatusPageLink('status page');
        var message = 'Refresh started';
        if (playlistName) {
            // This notification is always rendered with { html: true } so the status-page link
            // works, which means the name reaches innerHTML - escape it. A non-admin can name a
            // list, and the admin sees that name here when they refresh it.
            message += ' for ' + (listTypeName || 'list') + ' "' + SmartLists.escapeHtml(playlistName) + '"';
        }
        
        if (SmartLists.IS_USER_PAGE) {
            message += '. Your list will be updated in the background.';
        } else {
            message += '. Check the ' + statusLink + ' for progress.';
        }
        
        SmartLists.showNotification(message, 'info', { html: true });

        // Start aggressive polling on status page to catch the operation (admin only)
        if (!SmartLists.IS_USER_PAGE && window.SmartLists && window.SmartLists.Status && window.SmartLists.Status.startAggressivePolling) {
            window.SmartLists.Status.startAggressivePolling();
        }
    };

    SmartLists.refreshPlaylist = function (playlistId, playlistName) {
        const apiClient = SmartLists.getApiClient();

        // Show notification that refresh has started and start aggressive polling
        SmartLists.notifyRefreshQueued('List', playlistName);

        // Make API call (fire and forget - notification already shown)
        apiClient.ajax({
            type: 'POST',
            url: apiClient.getUrl(SmartLists.ENDPOINTS.base + '/' + playlistId + '/refresh'),
            contentType: 'application/json'
        }).then(function (response) {
            if (!response.ok) {
                // Try to parse error message from response
                return response.text().then(function (errorText) {
                    var errorMessage;
                    try {
                        errorMessage = SmartLists.pickErrorText(JSON.parse(errorText))
                            || errorText || 'Unknown error occurred';
                    } catch (e) {
                        errorMessage = errorText || 'Unknown error occurred';
                    }
                    throw new Error(errorMessage);
                });
            }

            // Success - operation is queued and will be processed in the background
            // No success notification needed since status page shows progress

            // Auto-refresh the playlist list to show updated LastRefreshed timestamp
            // Commented out to prevent page jump/scroll to top
            /*
            const page = document.querySelector('.SmartListsConfigurationPage');
            if (page) {
                SmartLists.loadPlaylistList(page);
            }
            */
        }).catch(async function (err) {

            // Extract error message using utility function
            const errorMessage = await SmartLists.extractErrorMessage(
                err,
                'An unexpected error occurred, check the logs for more details.'
            );

            const fullMessage = 'Failed to refresh list "' + (playlistName || 'Unknown') + '": ' + errorMessage;
            console.error('List refresh error:', fullMessage, err);
            SmartLists.showNotification(fullMessage, 'error');
        });
    };

    // ===== MISSING ITEMS (admin page only) =====
    // Shows the external-list entries that are not in the library, from
    // GET /Plugins/SmartLists/{id}/missing-items.

    var MUTED_DASH = '<span style="opacity: 0.6;">&mdash;</span>';

    // Applied over STYLES.modal.container: wider and scrollable, to fit the table
    var MISSING_ITEMS_MODAL_STYLES = {
        maxWidth: '900px',
        maxHeight: '85vh',
        overflowY: 'auto',
        boxSizing: 'border-box'
    };

    var missingItemsTypeLabel = function (kind) {
        return kind === 'Movie' ? 'Movie' : kind === 'Show' ? 'Series' : kind === 'Episode' ? 'Episode' : '';
    };

    var externalLinkHtml = function (href, text) {
        return '<a href="' + SmartLists.escapeHtmlAttribute(href) + '" target="_blank" rel="noopener noreferrer">' + SmartLists.escapeHtml(text) + '</a>';
    };

    var renderMissingEntryIds = function (entry) {
        const isMovie = entry.Kind === 'Movie';
        const isShow = entry.Kind === 'Show';
        const parts = [];
        if (entry.ImdbId) {
            parts.push(externalLinkHtml('https://www.imdb.com/title/' + encodeURIComponent(entry.ImdbId) + '/', 'IMDb ' + entry.ImdbId));
        }
        // TMDB and TVDB pages differ for movies and series, so other entries get plain text
        if (entry.TmdbId) {
            parts.push(isMovie || isShow
                ? externalLinkHtml('https://www.themoviedb.org/' + (isMovie ? 'movie' : 'tv') + '/' + encodeURIComponent(entry.TmdbId), 'TMDB ' + entry.TmdbId)
                : SmartLists.escapeHtml('TMDB ' + entry.TmdbId));
        }
        if (entry.TvdbId) {
            parts.push(isMovie || isShow
                ? externalLinkHtml('https://thetvdb.com/dereferrer/' + (isMovie ? 'movie' : 'series') + '/' + encodeURIComponent(entry.TvdbId), 'TVDB ' + entry.TvdbId)
                : SmartLists.escapeHtml('TVDB ' + entry.TvdbId));
        }
        return parts.length > 0 ? parts.join('<br>') : MUTED_DASH;
    };

    // The table is styled by the .missing-items-table rules in config.html
    var renderMissingItemsTable = function (missing) {
        let html = '<div style="overflow-x: auto;"><table class="missing-items-table">' +
            '<thead><tr><th>#</th><th>Title</th><th>Type</th><th>IDs</th></tr></thead><tbody>';
        missing.forEach(function (entry) {
            const typeLabel = missingItemsTypeLabel(entry.Kind);
            const titleHtml = entry.Title
                ? SmartLists.escapeHtml(entry.Title) + (entry.Year ? ' (' + SmartLists.escapeHtml(entry.Year) + ')' : '')
                : MUTED_DASH;
            html += '<tr>' +
                '<td>' + (entry.Position + 1) + '</td>' +
                '<td>' + titleHtml + '</td>' +
                '<td>' + (typeLabel ? SmartLists.escapeHtml(typeLabel) : MUTED_DASH) + '</td>' +
                '<td>' + renderMissingEntryIds(entry) + '</td>' +
                '</tr>';
        });
        return html + '</tbody></table></div>';
    };

    var relativeTimeHtml = function (iso) {
        return SmartLists.escapeHtml(SmartLists.formatRelativeTimeFromIso(iso, 'unknown time').toLowerCase());
    };

    var renderMissingItemsList = function (list) {
        // Rule URLs are user input: only link real web URLs, so a javascript: href is impossible
        const urlHtml = /^https?:\/\//i.test(list.Url) ? externalLinkHtml(list.Url, list.Url) : SmartLists.escapeHtml(list.Url);
        let html = '<div style="margin-top: 1.5em;">' +
            '<h3 style="margin: 0 0 0.5em 0; font-size: 1.05em; word-break: break-all;">' + urlHtml + '</h3>';

        if (list.Failure) {
            html += '<p style="margin: 0 0 0.5em 0; color: var(--jf-palette-warning-main); overflow-wrap: anywhere;">The last fetch failed (' +
                relativeTimeHtml(list.Failure.FailedAtUtc) + '): ' + SmartLists.escapeHtml(list.Failure.Reason) + '</p>';
        }

        // No fetch time means no successful fetch since the server started
        if (!list.FetchedAt) {
            return html + '<p>No data yet: this external list hasn\'t been fetched successfully since the server started. ' +
                'Refresh the list, wait for the refresh to finish, then open Missing items again.</p></div>';
        }
        if (list.IsMusic) {
            return html + '<p>Music lists are not supported.</p></div>';
        }

        const fetched = relativeTimeHtml(list.FetchedAt);
        if (list.TotalEntries === 0) {
            return html + '<p>The external list returned no entries when it was last fetched (' + fetched + ').</p></div>';
        }

        html += '<p style="margin: 0 0 0.5em 0;">' + list.Missing.length + ' of ' + list.TotalEntries + ' entries missing &middot; fetched ' + fetched + '</p>';
        if (!list.IsComplete) {
            html += '<p style="margin: 0 0 0.5em 0; color: var(--jf-palette-warning-main);">The list data is partial: the last fetch stopped before the end of the external list, so later entries were not checked.</p>';
        }
        html += list.Missing.length > 0 ? renderMissingItemsTable(list.Missing) : '<p>Nothing missing.</p>';
        return html + '</div>';
    };

    var renderMissingItems = function (lists) {
        let html = '<p style="margin-top: 0; opacity: 0.8;">Checked against the whole server library. Uses each external list as it was last fetched.</p>';
        if (lists.length === 0) {
            return html + '<p>This list has no External List rules that include items.</p>';
        }
        lists.forEach(function (list) {
            html += renderMissingItemsList(list);
        });
        return html;
    };

    var csvCell = function (value) {
        let s = value == null ? '' : String(value);
        // Titles come from external lists: stop spreadsheets from evaluating them as formulas
        if (/^[=+\-@\t\r]/.test(s)) {
            s = '\'' + s;
        }
        return '"' + s.replace(/"/g, '""') + '"';
    };

    var downloadMissingItemsCsv = function (lists, listName) {
        const rows = [['List URL', 'Position', 'Type', 'Title', 'Year', 'IMDb ID', 'TMDB ID', 'TVDB ID']];
        lists.forEach(function (list) {
            list.Missing.forEach(function (entry) {
                rows.push([list.Url, entry.Position + 1, missingItemsTypeLabel(entry.Kind),
                    entry.Title, entry.Year, entry.ImdbId, entry.TmdbId, entry.TvdbId]);
            });
        });
        // The byte-order mark makes Excel read the file as UTF-8
        const csv = '\uFEFF' + rows.map(function (row) {
            return row.map(csvCell).join(',');
        }).join('\r\n');

        SmartLists.downloadBlob(new Blob([csv], { type: 'text/csv;charset=utf-8' }),
            (String(listName || '').replace(/[^A-Za-z0-9 _-]/g, '').trim() || 'list') + '-missing-items.csv');
    };

    // The modal exists only in config.html, so this is a no-op on the user page
    SmartLists.showMissingItems = function (page, listId, listName) {
        const modal = page.querySelector('#missing-items-modal');
        if (!modal) return;

        // Clean up any existing modal listeners
        SmartLists.cleanupModalListeners(modal);

        const modalContainer = modal.querySelector('.custom-modal-container');
        SmartLists.applyStyles(modalContainer, SmartLists.STYLES.modal.container);
        SmartLists.applyStyles(modalContainer, MISSING_ITEMS_MODAL_STYLES);
        SmartLists.applyStyles(modal, SmartLists.STYLES.modal.backdrop);

        const bodyEl = modal.querySelector('#missing-items-body');
        const csvBtn = modal.querySelector('#missing-items-csv-btn');
        modal.querySelector('#missing-items-title').textContent = 'Missing items: ' + (listName || '');
        bodyEl.innerHTML = '<p>Loading...</p>';
        csvBtn.disabled = true;
        modal.classList.remove('hide');

        // A response is ignored once the modal has been closed or opened again
        const token = (modal._missingItemsToken || 0) + 1;
        modal._missingItemsToken = token;
        let data = null;

        // Create AbortController for modal event listeners
        const modalAbortController = SmartLists.createAbortController();
        const modalSignal = modalAbortController ? modalAbortController.signal : null;

        const cleanupAndClose = function () {
            modal.classList.add('hide');
            SmartLists.cleanupModalListeners(modal);
            modal._missingItemsToken = (modal._missingItemsToken || 0) + 1;
        };

        modal.querySelector('#missing-items-close-btn').addEventListener('click', function () {
            cleanupAndClose();
        }, SmartLists.getEventListenerOptions(modalSignal));

        modal.addEventListener('click', function (e) {
            if (e.target === modal) {
                cleanupAndClose();
            }
        }, SmartLists.getEventListenerOptions(modalSignal));

        csvBtn.addEventListener('click', function () {
            if (data) {
                downloadMissingItemsCsv(data, listName);
            }
        }, SmartLists.getEventListenerOptions(modalSignal));

        // Store abort controller for cleanup
        modal._modalAbortController = modalAbortController;

        const apiClient = SmartLists.getApiClient();
        apiClient.ajax({
            type: 'GET',
            url: apiClient.getUrl(SmartLists.ENDPOINTS.base + '/' + encodeURIComponent(listId) + '/missing-items'),
            contentType: 'application/json'
        }).then(function (response) {
            if (!response.ok) {
                // handleApiError reads the error body from the Response
                throw response;
            }
            return response.json();
        }).then(function (lists) {
            if (modal._missingItemsToken !== token) return;
            data = lists;
            bodyEl.innerHTML = renderMissingItems(lists);
            csvBtn.disabled = !lists.some(function (list) {
                return list.Missing.length > 0;
            });
        }).catch(function (err) {
            if (modal._missingItemsToken !== token) return;
            cleanupAndClose();
            console.error('Missing items error:', err);
            SmartLists.handleApiError(err, 'Failed to load missing items');
        });
    };

    SmartLists.deletePlaylist = async function (page, listId, listName) {
        await SmartLists.performListAction(page, listId, listName, {
            actionType: 'delete',
            apiPath: '',
            httpMethod: 'DELETE',
            getQueryParams: function (page) {
                const checkbox = page.querySelector('#delete-jellyfin-playlist-checkbox');
                const deleteJellyfinList = checkbox ? checkbox.checked : false;
                return 'deleteJellyfinList=' + deleteJellyfinList;
            },
            formatSuccessMessage: function (name, page) {
                const checkbox = page.querySelector('#delete-jellyfin-playlist-checkbox');
                const deleteJellyfinList = checkbox ? checkbox.checked : false;
                const action = deleteJellyfinList ? 'deleted' : 'suffix/prefix removed (if any) and configuration deleted';
                return 'List "' + name + '" ' + action + ' successfully.';
            }
        });
    };

    SmartLists.enablePlaylist = async function (page, listId, listName) {
        await SmartLists.performListAction(page, listId, listName, {
            actionType: 'enable',
            apiPath: '/enable',
            httpMethod: 'POST',
            formatSuccessMessage: function (name) {
                return 'List "' + name + '" has been refreshed successfully.';
            }
        });
    };

    SmartLists.disablePlaylist = async function (page, listId, listName) {
        await SmartLists.performListAction(page, listId, listName, {
            actionType: 'disable',
            apiPath: '/disable',
            httpMethod: 'POST',
            formatSuccessMessage: function (name) {
                return 'List "' + name + '" has been disabled.';
            }
        });
    };

    SmartLists.convertPlaylist = async function (page, listId, listName, targetType) {
        const apiClient = SmartLists.getApiClient();

        try {
            // First, get the current list data
            const getUrl = SmartLists.ENDPOINTS.base + '/' + listId;
            const getResponse = await apiClient.ajax({
                type: 'GET',
                url: apiClient.getUrl(getUrl),
                contentType: 'application/json'
            });

            if (!getResponse.ok) {
                const errorMessage = await SmartLists.extractErrorMessage(getResponse, 'HTTP ' + getResponse.status);
                SmartLists.showNotification('Failed to fetch list: ' + errorMessage, 'error');
                return;
            }

            const listData = await getResponse.json();

            // Reconstruct object with Type FIRST - required for System.Text.Json polymorphic deserialization
            const { Type: _oldType, ...rest } = listData;
            const convertedData = { Type: targetType, ...rest };

            // PUT the updated list back
            const putUrl = SmartLists.ENDPOINTS.base + '/' + listId;
            const putResponse = await apiClient.ajax({
                type: 'PUT',
                url: apiClient.getUrl(putUrl),
                contentType: 'application/json',
                data: JSON.stringify(convertedData)
            });

            if (!putResponse.ok) {
                const errorMessage = await SmartLists.extractErrorMessage(putResponse, 'HTTP ' + putResponse.status);
                SmartLists.showNotification('Failed to convert list: ' + errorMessage, 'error');
                return;
            }

            // Show success message
            var isEnabled = listData.Enabled !== false;

            // Only show status page link if list is enabled (will refresh) and on admin page
            var includeStatusLink = !SmartLists.IS_USER_PAGE && isEnabled;

            // The status link forces html: true, which sends the whole message through innerHTML -
            // escape the user-controlled name in that case.
            var displayName = includeStatusLink ? SmartLists.escapeHtml(listName) : listName;
            var successMessage = 'List "' + displayName + '" converted to ' + targetType.toLowerCase() + '.';
            if (includeStatusLink) {
                var statusLink = SmartLists.createStatusPageLink('status page');
                successMessage += ' Check the ' + statusLink + ' for progress.';
            }
            SmartLists.showNotification(successMessage, 'success', { html: includeStatusLink });

            // Reload list to show updated state
            if (SmartLists.loadPlaylistList) {
                SmartLists.loadPlaylistList(page);
            }
        } catch (err) {
            console.error('Error converting list:', listId, err);
            // apiClient.ajax rejects with the Response for a 4xx, and a Response has no .message -
            // extractErrorMessage knows both shapes and pulls the ProblemDetails text out.
            const errorMessage = await SmartLists.extractErrorMessage(err, 'Unknown error');
            SmartLists.showNotification('Failed to convert list: ' + errorMessage, 'error');
        }
    };

    SmartLists.showDeleteConfirm = function (page, listId, listName) {
        const confirmText = 'Are you sure you want to delete the smart list "' + listName + '"? This cannot be undone.';

        SmartLists.showDeleteModal(page, confirmText, function () {
            SmartLists.deletePlaylist(page, listId, listName);
        });
    };

    // Note: formatPlaylistDisplayValues is defined in config-formatters.js to avoid duplication

    // ===== SEARCH INPUT STATE MANAGEMENT =====
    SmartLists.setSearchInputState = function (page, disabled, placeholder) {
        placeholder = placeholder !== undefined ? placeholder : 'Search lists...';
        try {
            const searchInput = page.querySelector('#playlistSearchInput');
            const clearSearchBtn = page.querySelector('#clearSearchBtn');

            if (searchInput) {
                searchInput.disabled = disabled;
                searchInput.placeholder = placeholder;

                // Store original state to restore later if needed
                if (!page._originalSearchState) {
                    page._originalSearchState = {
                        disabled: false,
                        placeholder: 'Search lists...'
                    };
                }
            }

            // Only hide clear button when disabling, let updateClearButtonVisibility handle showing it
            if (clearSearchBtn && disabled) {
                clearSearchBtn.style.display = 'none';
            }
        } catch (err) {
            console.error('Error setting search input state:', err);
        }
    };

    // Note: getPeopleFieldDisplayName is defined in config-formatters.js to avoid duplication

    // Populate the bumper section from a playlist's
    // Bumpers config, clearing existing bumper rules first; shared by edit and clone paths.
    SmartLists.populateBumperConfigIntoForm = function (page, playlist) {
        const bumperRulesContainer = page.querySelector('#bumper-rules-container');
        if (bumperRulesContainer) {
            // Clean up existing event listeners before clearing rules to avoid leaks
            bumperRulesContainer.querySelectorAll('.rule-row').forEach(function (rule) {
                SmartLists.cleanupRuleEventListeners(rule);
            });
            bumperRulesContainer.innerHTML = '';
        }
        const bumperMediaSelect = page.querySelector('#bumperMediaType');
        const bumperOrderSelect = page.querySelector('#bumperOrder');
        const bumperIntervalInput = page.querySelector('#bumperInterval');
        const bumperBreakSizeInput = page.querySelector('#bumperBreakSize');
        if (playlist.Bumpers && playlist.Bumpers.ExpressionSets && playlist.Bumpers.ExpressionSets.length > 0) {
            if (bumperMediaSelect) {
                const savedType = (playlist.Bumpers.MediaTypes && playlist.Bumpers.MediaTypes.length > 0) ? playlist.Bumpers.MediaTypes[0] : '';
                bumperMediaSelect.value = savedType;
                if (bumperMediaSelect.value !== savedType) {
                    SmartLists.showNotification('Bumper media type "' + savedType + '" is not supported for playlists - bumper configuration disabled.');
                }
            }
            if (bumperOrderSelect) { bumperOrderSelect.value = playlist.Bumpers.BumperOrder || 'Random'; }
            if (bumperIntervalInput) { bumperIntervalInput.value = playlist.Bumpers.Interval || 1; }
            if (bumperBreakSizeInput) { bumperBreakSizeInput.value = playlist.Bumpers.BreakSize || 1; }
            SmartLists.setElementChecked(page, '#bumperAlternateRuleGroups', playlist.Bumpers.AlternateRuleGroups === true);
            playlist.Bumpers.ExpressionSets.forEach(function (expressionSet, setIndex) {
                const logicGroup = setIndex === 0 ? SmartLists.createInitialLogicGroup(page, 'bumper') : SmartLists.addNewLogicGroup(page, 'bumper');
                SmartLists.populateLogicGroupExpressions(page, logicGroup, expressionSet);
            });
        } else {
            if (bumperMediaSelect) { bumperMediaSelect.value = ''; }
            if (bumperOrderSelect) { bumperOrderSelect.value = 'Random'; }
            if (bumperIntervalInput) { bumperIntervalInput.value = 1; }
            if (bumperBreakSizeInput) { bumperBreakSizeInput.value = 1; }
            SmartLists.setElementChecked(page, '#bumperAlternateRuleGroups', false);
        }
        SmartLists.updateBumperSectionVisibility(page);
    };

    // ===== GENERATE RULES HTML =====
    SmartLists.generateRulesHtml = async function (playlist, apiClient) {
        let rulesHtml = '';
        if (playlist.ExpressionSets && playlist.ExpressionSets.length > 0) {
            for (let groupIndex = 0; groupIndex < playlist.ExpressionSets.length; groupIndex++) {
                const expressionSet = playlist.ExpressionSets[groupIndex];
                if (groupIndex > 0) {
                    rulesHtml += '<strong style="opacity: 0.6;">OR</strong><br>';
                }

                if (expressionSet.Expressions && expressionSet.Expressions.length > 0) {
                    rulesHtml += '<div class="paperList" style="padding: 0.6em; border: 1px solid var(--jf-palette-divider); margin: 0.3em 0;">';

                    for (let ruleIndex = 0; ruleIndex < expressionSet.Expressions.length; ruleIndex++) {
                        const rule = expressionSet.Expressions[ruleIndex];
                        if (ruleIndex > 0) {
                            rulesHtml += '<br><em style="opacity: 0.6; font-size: 0.9em;">AND</em><br>';
                        }

                        let fieldName = rule.MemberName;
                        if (fieldName === 'ItemType') fieldName = 'Media Type';
                        if (fieldName === 'RuntimeMinutes') fieldName = 'Runtime';

                        // Map people field names to friendly display names
                        const displayName = SmartLists.getPeopleFieldDisplayName(fieldName);
                        if (displayName !== fieldName) {
                            fieldName = displayName;
                        }
                        let operator = rule.Operator;
                        switch (operator) {
                            case 'Equal': operator = 'equals'; break;
                            case 'NotEqual': operator = 'not equals'; break;
                            case 'Contains': operator = 'contains'; break;
                            case 'NotContains': operator = "not contains"; break;
                            case 'IsIn': operator = 'is in'; break;
                            case 'IsNotIn': operator = 'is not in'; break;
                            case 'GreaterThan': operator = '>'; break;
                            case 'LessThan': operator = '<'; break;
                            case 'After': operator = 'after'; break;
                            case 'Before': operator = 'before'; break;
                            case 'GreaterThanOrEqual': operator = '>='; break;
                            case 'LessThanOrEqual': operator = '<='; break;
                            case 'MatchRegex': operator = 'matches regex'; break;
                            case 'IsEmpty': operator = 'is empty'; break;
                            case 'IsNotEmpty': operator = 'is not empty'; break;
                        }
                        let value = rule.TargetValue;
                        if (rule.MemberName === 'PlaybackStatus') {
                            if (value === 'Played') { value = 'Played'; }
                            else if (value === 'InProgress') { value = 'In Progress'; }
                            else if (value === 'Unplayed') { value = 'Unplayed'; }
                        }
                        if (rule.MemberName === 'NextUnwatched') { value = value === 'true' ? 'Yes (Next to Watch)' : 'No (Not Next)'; }

                        // Format weekday operator value to show day name instead of number
                        if (rule.Operator === 'Weekday') {
                            value = SmartLists.getDayNameFromValue(value);
                        }
                        if (rule.MemberName === 'RuntimeMinutes') {
                            value = value + ' ' + (String(rule.RuntimeUnit).toLowerCase() === 'seconds' ? 'seconds' : 'minutes');
                        }
                        // "is empty" / "is not empty" have no value to show
                        const valueText = SmartLists.VALUELESS_OPERATORS.indexOf(rule.Operator) !== -1 ? '' : ' "' + SmartLists.escapeHtml(value) + '"';

                        // Check if this rule has a specific user and resolve username
                        // Skip showing user info on user pages since users only see their own playlists
                        let userInfo = '';
                        if (!SmartLists.IS_USER_PAGE && rule.UserId && rule.UserId !== '00000000-0000-0000-0000-000000000000') {
                            try {
                                const userName = await SmartLists.resolveUserIdToName(apiClient, rule.UserId);
                                userInfo = ' for ' + (userName || 'Unknown User');
                            } catch (err) {
                                console.error('Error resolving username for rule:', err);
                                userInfo = ' for specific user';
                            }
                        }

                        // Add NextUnwatched configuration info
                        let nextUnwatchedInfo = '';
                        if (rule.MemberName === 'NextUnwatched' && rule.IncludeUnwatchedSeries !== undefined) {
                            nextUnwatchedInfo = rule.IncludeUnwatchedSeries ? ' (including unwatched series)' : ' (excluding unwatched series)';
                        }

                        // Add unknown-date configuration info
                        let unknownDateInfo = '';
                        if (rule.IncludeUnknownDates === true) {
                            unknownDateInfo = ' (including unknown dates)';
                        }

                        // Add Collections configuration info
                        let collectionsInfo = '';
                        if (rule.MemberName === 'Collections') {
                            var collectionParts = [];
                            if (rule.IncludeEpisodesWithinSeries === true) {
                                collectionParts.push('including episodes within series');
                            }
                            // Add depth info if set
                            if (rule.CollectionSearchDepth !== undefined && rule.CollectionSearchDepth !== null && rule.CollectionSearchDepth > 0) {
                                collectionParts.push('depth: ' + rule.CollectionSearchDepth);
                            }
                            if (collectionParts.length > 0) {
                                collectionsInfo = ' (' + collectionParts.join(', ') + ')';
                            }
                        }

                        // Add Tags configuration info. The legacy IncludeParentSeries*/IncludeParentAlbum*
                        // keys are still read here (permanently): rules saved by older builds carry
                        // only those, and would otherwise lose their suffix on the card.
                        let tagsInfo = '';
                        if (rule.MemberName === 'Tags') {
                            if (rule.OnlyParentTags === true) {
                                tagsInfo = ' (only parent tags)';
                            } else if (rule.IncludeParentTags === true || rule.IncludeParentSeriesTags === true || rule.IncludeParentAlbumTags === true) {
                                tagsInfo = ' (including parent tags)';
                            }
                        }

                        // Add Studios configuration info
                        let studiosInfo = '';
                        if (rule.MemberName === 'Studios') {
                            if (rule.OnlyParentStudios === true) {
                                studiosInfo = ' (only parent studios)';
                            } else if (rule.IncludeParentStudios === true || rule.IncludeParentSeriesStudios === true || rule.IncludeParentAlbumStudios === true) {
                                studiosInfo = ' (including parent studios)';
                            }
                        }

                        // Add Genres configuration info
                        let genresInfo = '';
                        if (rule.MemberName === 'Genres') {
                            if (rule.OnlyAlbumGenres === true) {
                                genresInfo = ' (only album genres)';
                            } else if (rule.OnlyParentGenres === true) {
                                genresInfo = ' (only parent genres)';
                            } else if (rule.IncludeParentGenres === true || rule.IncludeParentSeriesGenres === true || rule.IncludeParentAlbumGenres === true) {
                                genresInfo = ' (including parent genres)';
                            }
                        }

                        // Add IsFavorite configuration info
                        let isFavoriteInfo = '';
                        if (rule.MemberName === 'IsFavorite') {
                            if (rule.OnlyParentFavorite === true) {
                                isFavoriteInfo = ' (only parent favorites)';
                            } else if (rule.IncludeParentFavorite === true) {
                                isFavoriteInfo = ' (including parent favorites)';
                            }
                        }

                        // Add AudioLanguages configuration info
                        let audioLanguagesInfo = '';
                        if (rule.MemberName === 'AudioLanguages' && rule.OnlyDefaultAudioLanguage === true) {
                            audioLanguagesInfo = ' (default only)';
                        }

                        // Add SimilarTo comparison fields info
                        let similarityInfo = '';
                        if (rule.MemberName === 'SimilarTo') {
                            if (playlist.SimilarityComparisonFields && playlist.SimilarityComparisonFields.length > 0) {
                                similarityInfo = ' (comparing: ' + playlist.SimilarityComparisonFields.join(', ') + ')';
                            } else {
                                similarityInfo = ' (comparing: Genre, Tags)'; // Default
                            }
                        }

                        rulesHtml += '<span style="font-family: monospace; background: var(--jf-palette-background-paper); border: 1px solid var(--jf-palette-divider); padding: 4px 4px; border-radius: 3px;">';
                        rulesHtml += SmartLists.escapeHtml(fieldName) + ' ' + SmartLists.escapeHtml(operator) + valueText + SmartLists.escapeHtml(userInfo) + SmartLists.escapeHtml(nextUnwatchedInfo) + SmartLists.escapeHtml(unknownDateInfo) + SmartLists.escapeHtml(collectionsInfo) + SmartLists.escapeHtml(tagsInfo) + SmartLists.escapeHtml(studiosInfo) + SmartLists.escapeHtml(genresInfo) + SmartLists.escapeHtml(isFavoriteInfo) + SmartLists.escapeHtml(audioLanguagesInfo) + SmartLists.escapeHtml(similarityInfo);
                        rulesHtml += '</span>';
                    }

                    // Add MaxItems indicator if this group has a limit
                    if (expressionSet.MaxItems !== undefined && expressionSet.MaxItems !== null) {
                        rulesHtml += '<br><span style="opacity: 0.6; font-size: 0.9em;">↳ Max ' + SmartLists.escapeHtml(expressionSet.MaxItems.toString()) + ' items from this group</span>';
                    }

                    rulesHtml += '</div>';
                }
            }
        } else {
            rulesHtml = 'No rules defined';
        }
        return rulesHtml;
    };

    // True when the list has an External List rule. The server reports its "equals" rules, and says
    // so when there are none. Only main rule groups count, not bumpers.
    var hasMissingItemsAction = function (playlist) {
        return (playlist.ExpressionSets || []).some(function (set) {
            return (set.Expressions || []).some(function (expr) {
                return expr.MemberName === 'ExternalList';
            });
        });
    };

    // ===== GENERATE PLAYLIST CARD HTML =====
    SmartLists.generatePlaylistCardHtml = function (playlist, rulesHtml, resolvedUserName, createdByUserName) {
        // Dynamically detect if we're on the user page (instead of relying on global flag)
        const isUserPage = document.querySelector('.SmartListsUserPage') !== null;
        
        // Determine list type
        const listType = playlist.Type || 'Playlist';
        const isCollection = listType === 'Collection';

        const isPublic = playlist.Public ? 'Public' : 'Private';
        const isEnabled = playlist.Enabled !== false; // Default to true for backward compatibility
        const enabledStatus = isEnabled ? '' : 'Disabled';
        const enabledStatusColor = isEnabled ? 'var(--jf-palette-success-main)' : 'var(--jf-palette-error-main)';
        const statusDisplayText = isEnabled ? 'Enabled' : 'Disabled';
        const autoRefreshMode = playlist.AutoRefresh || 'Never';
        const autoRefreshDisplay = autoRefreshMode === 'Never' ? 'Manual/scheduled only' :
            autoRefreshMode === 'OnLibraryChanges' ? 'On library changes - When new items are added' :
                autoRefreshMode === 'OnAllChanges' ? 'On all changes - Including playback status' : autoRefreshMode;
        const scheduleDisplay = SmartLists.formatScheduleDisplay(playlist);
        const visibilityScheduleDisplay = SmartLists.formatVisibilityScheduleDisplay(playlist);

        // Format last scheduled refresh display
        const lastRefreshDisplay = SmartLists.formatRelativeTimeFromIso(playlist.LastRefreshed, 'N/A') || 'N/A';
        const dateCreatedDisplay = SmartLists.formatRelativeTimeFromIso(playlist.DateCreated, 'Unknown');
        const sortName = SmartLists.formatSortDisplay(playlist);

        // Use the resolved username passed as parameter (for playlists) or libraries (for collections)
        const userName = resolvedUserName || 'Unknown User';
        const createdBy = createdByUserName || 'Unknown';
        const playlistId = playlist.Id || 'NO_ID';
        // Missing items is admin-only: lists are fetched with admin-configured keys, so the
        // full external list contents must not be shown on the user page.
        const showMissingItems = !isUserPage && hasMissingItemsAction(playlist);

        // Collections are server-wide, no library assignment needed
        // Create individual media type labels - filter out collection-only types for playlists (not supported due to Jellyfin limitations)
        let mediaTypesArray = [];
        if (playlist.MediaTypes && playlist.MediaTypes.length > 0) {
            // Only filter collection-only types for Playlists (Collections support all types)
            const isPlaylist = playlist.Type === 'Playlist' || !playlist.Type; // Default to Playlist if Type not set
            const validTypes = isPlaylist
                ? playlist.MediaTypes.filter(function (type) {
                    return !SmartLists.mediaTypes.some(function (mt) {
                        return mt.Value === type && mt.CollectionOnly;
                    });
                })
                : playlist.MediaTypes; // Collections: show all types
            mediaTypesArray = validTypes.length > 0 ? validTypes : ['Unknown'];
        } else {
            mediaTypesArray = ['Unknown'];
        }

        const displayValues = SmartLists.formatPlaylistDisplayValues(playlist);
        const maxItemsDisplay = displayValues.maxItemsDisplay;
        const maxPlayTimeDisplay = displayValues.maxPlayTimeDisplay;

        // Format media types for display in Properties table
        const mediaTypesDisplayText = mediaTypesArray.join(', ');

        // Format playlist statistics for header display
        const itemCount = playlist.ItemCount !== undefined && playlist.ItemCount !== null ? playlist.ItemCount : null;
        const totalRuntime = playlist.TotalRuntimeMinutes ? SmartLists.formatRuntime(playlist.TotalRuntimeMinutes) : null;
        const totalRuntimeLong = playlist.TotalRuntimeMinutes ? SmartLists.formatRuntimeLong(playlist.TotalRuntimeMinutes) : null;

        // Build stats display string for header
        const statsElements = [];
        if (itemCount !== null) {
            statsElements.push(itemCount + ' item' + (itemCount === 1 ? '' : 's'));
        }
        if (totalRuntime) {
            statsElements.push(totalRuntime);
        }
        const statsDisplay = statsElements.length > 0 ? statsElements.join(' · ') : '';

        // Escape all dynamic content to prevent XSS
        const eName = SmartLists.escapeHtml(playlist.Name || '');
        const eId = SmartLists.escapeHtml(playlist.Id || '');
        const eUserName = SmartLists.escapeHtml(userName || '');
        const eCreatedBy = SmartLists.escapeHtml(createdBy || 'Unknown');
        const eSortName = SmartLists.escapeHtml(sortName);
        const eMaxItems = SmartLists.escapeHtml(maxItemsDisplay);
        const eMaxPlayTime = SmartLists.escapeHtml(maxPlayTimeDisplay);
        const eAutoRefreshDisplay = SmartLists.escapeHtml(autoRefreshDisplay);
        const eScheduleDisplay = SmartLists.escapeHtml(scheduleDisplay);
        const eVisibilityScheduleDisplay = SmartLists.escapeHtml(visibilityScheduleDisplay);
        const eLastRefreshDisplay = SmartLists.escapeHtml(lastRefreshDisplay);
        const eDateCreatedDisplay = SmartLists.escapeHtml(dateCreatedDisplay);
        const eStatusDisplayText = SmartLists.escapeHtml(statusDisplayText);
        const eMediaTypesDisplayText = SmartLists.escapeHtml(mediaTypesDisplayText);
        const eStatsDisplay = SmartLists.escapeHtml(statsDisplay);
        const eTotalRuntimeLong = totalRuntimeLong ? SmartLists.escapeHtml(totalRuntimeLong) : null;
        const eListType = SmartLists.escapeHtml(listType);
        const tagsDisplayText = playlist.Tags && playlist.Tags.length > 0 ? playlist.Tags.join(', ') : 'Not set';
        const favoriteDisplayText = playlist.Favorite === true ? 'Mark as favorite' :
            (playlist.Favorite === false ? 'Mark as not favorite' : 'Leave unchanged');
        const eTagsDisplayText = SmartLists.escapeHtml(tagsDisplayText);
        const eFavoriteDisplayText = SmartLists.escapeHtml(favoriteDisplayText);
        const eRandomGroupSelectionDisplay = SmartLists.escapeHtml(SmartLists.formatRandomGroupSelectionDisplay(playlist));
        const eBumpersDisplay = SmartLists.escapeHtml(SmartLists.formatBumpersDisplay(playlist));

        // Build custom images display
        var customImagesHtml = '';
        var hasCustomImages = playlist.CustomImages && Object.keys(playlist.CustomImages).length > 0;

        if (hasCustomImages) {
            var imageLinks = [];
            for (var imgType in playlist.CustomImages) {
                if (playlist.CustomImages.hasOwnProperty(imgType)) {
                    var imgUrl = SmartLists.getImageDisplayUrl ? SmartLists.getImageDisplayUrl(playlistId, imgType) : '#';
                    imageLinks.push('<a href="' + SmartLists.escapeHtmlAttribute(imgUrl) + '" target="_blank" rel="noopener noreferrer" style="color: var(--jf-palette-primary);">' + SmartLists.escapeHtml(imgType) + '</a>');
                }
            }
            customImagesHtml = imageLinks.join(', ');
        }

        // Show custom images or auto-generated status for collections
        if (isCollection) {
            if (hasCustomImages) {
                // Show custom images - auto-generation only applies for missing Primary/Thumb
                var hasCustomPrimary = playlist.CustomImages && playlist.CustomImages.Primary;
                var hasCustomThumb = playlist.CustomImages && playlist.CustomImages.Thumb;
                if (!hasCustomPrimary || !hasCustomThumb) {
                    var autoGenTypes = [];
                    if (!hasCustomPrimary) autoGenTypes.push('Primary');
                    if (!hasCustomThumb) autoGenTypes.push('Thumb');
                    customImagesHtml = customImagesHtml + ' <span style="color: var(--jf-palette-text-secondary);">(Auto: ' + autoGenTypes.join(', ') + ')</span>';
                }
            } else {
                customImagesHtml = '<span style="color: var(--jf-palette-text-secondary);">Auto-generated (Primary & Thumbnail)</span>';
            }
        } else if (!hasCustomImages) {
            customImagesHtml = 'None';
        }

        // Helper function to build Jellyfin URL from ID
        const buildJellyfinUrl = function (jellyfinId) {
            if (!jellyfinId || jellyfinId === '' || jellyfinId === '00000000-0000-0000-0000-000000000000') {
                return null;
            }
            try {
                const apiClient = SmartLists.getApiClient();
                const serverId = apiClient.serverId();
                const baseUrl = apiClient.serverAddress();
                return baseUrl + '/web/#/details?id=' + encodeURIComponent(jellyfinId) + '&serverId=' + encodeURIComponent(serverId);
            } catch (err) {
                console.error('Error building Jellyfin URL:', err);
                // Fallback: try without serverId
                try {
                    const apiClient = SmartLists.getApiClient();
                    const baseUrl = apiClient.serverAddress();
                    return baseUrl + '/web/#/details?id=' + encodeURIComponent(jellyfinId);
                } catch (fallbackErr) {
                    console.error('Error building Jellyfin URL (fallback):', fallbackErr);
                    return null;
                }
            }
        };

        // Build Jellyfin playlist/collection link info
        // For playlists: show current user's link (if any) + count of others
        // For collections: show single link
        let jellyfinLinkHtml = '';

        if (isEnabled) {
            if (isCollection) {
                // Collections: single ID, show simple link
                const jellyfinId = playlist.JellyfinCollectionId;
                const url = buildJellyfinUrl(jellyfinId);
                if (url) {
                    jellyfinLinkHtml = ' - <a href="' + SmartLists.escapeHtmlAttribute(url) + '" target="_blank" rel="noopener noreferrer" style="color: var(--jf-palette-primary-main); text-decoration: none;">View in Jellyfin</a>';
                }
            } else {
                // Playlists: show current user's playlist (if they have one) + count of others
                if (playlist.UserPlaylists && playlist.UserPlaylists.length > 0) {
                    try {
                        const apiClient = SmartLists.getApiClient();
                        const currentUserId = apiClient.getCurrentUserId();
                        const normalizedCurrentUserId = normalizeUserId(currentUserId);

                        // Find current user's playlist
                        let currentUserPlaylist = null;
                        let otherUsersCount = 0;

                        playlist.UserPlaylists.forEach(function (userPlaylist) {
                            const normalizedUserId = normalizeUserId(userPlaylist.UserId);
                            if (normalizedUserId === normalizedCurrentUserId) {
                                currentUserPlaylist = userPlaylist;
                            } else {
                                otherUsersCount++;
                            }
                        });

                        if (currentUserPlaylist) {
                            const url = buildJellyfinUrl(currentUserPlaylist.JellyfinPlaylistId);
                            if (url) {
                                jellyfinLinkHtml = ' - <a href="' + SmartLists.escapeHtmlAttribute(url) + '" target="_blank" rel="noopener noreferrer" style="color: var(--jf-palette-primary-main); text-decoration: none;">View in Jellyfin</a>';

                                // Add count of other users if any
                                if (otherUsersCount > 0) {
                                    jellyfinLinkHtml += ' <span style="opacity: 0.6; font-size: 0.9em;">(+' + otherUsersCount + ' other' + (otherUsersCount === 1 ? '' : 's') + ')</span>';
                                }
                            }
                        } else if (otherUsersCount > 0) {
                            // Current user doesn't have this playlist, just show count
                            jellyfinLinkHtml = ' - <span style="opacity: 0.6; font-style: italic;">(' + playlist.UserPlaylists.length + ' user' + (playlist.UserPlaylists.length === 1 ? '' : 's') + ')</span>';
                        }
                    } catch (err) {
                        console.error('Error getting current user ID:', err);
                        // Fallback: show count only
                        jellyfinLinkHtml = ' - <span style="opacity: 0.6; font-style: italic;">(' + playlist.UserPlaylists.length + ' user' + (playlist.UserPlaylists.length === 1 ? '' : 's') + ')</span>';
                    }
                } else {
                    // Fallback: single playlist (backwards compatibility)
                    const jellyfinId = playlist.JellyfinPlaylistId;
                    const url = buildJellyfinUrl(jellyfinId);
                    if (url) {
                        jellyfinLinkHtml = ' - <a href="' + SmartLists.escapeHtmlAttribute(url) + '" target="_blank" rel="noopener noreferrer" style="color: var(--jf-palette-primary-main); text-decoration: none;">View in Jellyfin</a>';
                    }
                }
            }
        }

        // Generate collapsible playlist card with improved styling
        return '<div class="inputContainer playlist-card paperList" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-enabled="' + (isEnabled ? 'true' : 'false') + '" data-list-type="' + SmartLists.escapeHtmlAttribute(listType) + '" style="border: 1px solid var(--jf-palette-divider); margin-bottom: 1em;">' +
            // Compact header (always visible)
            '<div class="playlist-header" style="padding: 0.75em; cursor: pointer; display: flex; align-items: center; justify-content: space-between;">' +
            '<div class="playlist-header-left" style="display: flex; align-items: center; flex: 1; min-width: 0;">' +
            '<label class="emby-checkbox-label" style="width: auto; min-width: auto; margin-right: 0.3em; margin-left: 0.3em; flex-shrink: 0;">' +
            '<input type="checkbox" is="emby-checkbox" data-embycheckbox="true" class="emby-checkbox playlist-checkbox" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '">' +
            '<span class="checkboxLabel" style="display: none;"></span>' +
            '<span class="checkboxOutline">' +
            '<span class="material-icons checkboxIcon checkboxIcon-checked check" aria-hidden="true"></span>' +
            '<span class="material-icons checkboxIcon checkboxIcon-unchecked" aria-hidden="true"></span>' +
            '</span>' +
            '</label>' +
            '<span class="playlist-expand-icon" style="margin-right: 0.5em; font-family: monospace; font-size: 1.2em; opacity: 0.6; flex-shrink: 0;">▶</span>' +
            '<h3 style="margin: 0; flex: 1.5; min-width: 0; word-wrap: break-word; padding-right: 0.5em;">' + eName + '</h3>' +
            (enabledStatus ? '<span class="playlist-status" style="color: ' + enabledStatusColor + '; font-weight: bold; flex-shrink: 0; line-height: 1.5; align-self: center;">' + enabledStatus + '</span>' : '') +
            (enabledStatus && eStatsDisplay ? '<span class="playlist-status-divider" style="width: 1px; height: 1.2em; background: var(--jf-palette-divider); opacity: 0.5; margin: 0 0.75em; flex-shrink: 0; align-self: center;"></span>' : '') +
            (eStatsDisplay ? '<span class="playlist-stats" style="opacity: 0.6; font-size: 0.85em; flex-shrink: 0; font-weight: normal; line-height: 1.5; align-self: center;">' + eStatsDisplay + '</span>' : '') +
            '</div>' +
            '<div class="playlist-header-right" style="display: flex; align-items: center; gap: 0.75em; margin-left: 1em; margin-right: 0;">' +
            // Divider before type
            '<span class="playlist-header-divider" style="width: 1px; height: 1.2em; background: var(--jf-palette-divider); opacity: 0.5;"></span>' +
            '<span class="playlist-type-label" style="font-size: 0.85em; opacity: 0.6; white-space: nowrap;">' + SmartLists.escapeHtml(listType) + '</span>' +
            // Divider before kebab
            '<span class="playlist-header-divider" style="width: 1px; height: 1.2em; background: var(--jf-palette-divider); opacity: 0.5;"></span>' +
            // Kebab menu
            '<div class="playlist-quick-actions" style="margin-left: -0.5em;">' +
            '<div class="playlist-kebab-container">' +
            '<button type="button" class="playlist-quick-action-btn kebab-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" title="Actions">' +
            '<span class="material-icons">more_vert</span>' +
            '</button>' +
            '<div class="playlist-kebab-menu paperList" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '">' +
            '<button type="button" class="playlist-kebab-menu-item kebab-edit-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '">' +
            '<span class="material-icons">edit</span><span>Edit</span>' +
            '</button>' +
            '<button type="button" class="playlist-kebab-menu-item kebab-clone-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '">' +
            '<span class="material-icons">content_copy</span><span>Clone</span>' +
            '</button>' +
            '<button type="button" class="playlist-kebab-menu-item kebab-refresh-btn' + (isEnabled ? '' : ' disabled') + '" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '"' +
            (isEnabled ? '' : ' title="Cannot refresh disabled list"') + '>' +
            '<span class="material-icons">refresh</span><span>Refresh</span>' +
            '</button>' +
            (showMissingItems ?
                '<button type="button" class="playlist-kebab-menu-item kebab-missing-items-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '">' +
                '<span class="material-icons">playlist_remove</span><span>Missing items</span>' +
                '</button>' :
                ''
            ) +
            (isEnabled ?
                '<button type="button" class="playlist-kebab-menu-item kebab-disable-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '">' +
                '<span class="material-icons">pause_circle</span><span>Disable</span>' +
                '</button>' :
                '<button type="button" class="playlist-kebab-menu-item kebab-enable-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '">' +
                '<span class="material-icons">play_circle</span><span>Enable</span>' +
                '</button>'
            ) +
            '<button type="button" class="playlist-kebab-menu-item kebab-convert-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '" data-target-type="' + (listType === 'Playlist' ? 'Collection' : 'Playlist') + '">' +
            '<span class="material-icons">swap_horiz</span><span>Convert to ' + (listType === 'Playlist' ? 'Collection' : 'Playlist') + '</span>' +
            '</button>' +
            '<div class="playlist-kebab-menu-divider"></div>' +
            '<button type="button" class="playlist-kebab-menu-item kebab-delete-btn danger" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '">' +
            '<span class="material-icons">delete</span><span>Delete</span>' +
            '</button>' +
            '</div>' +
            '</div>' +
            '</div>' +
            '</div>' +
            '</div>' +

            // Detailed content (initially hidden)
            '<div class="playlist-details" style="display: none; padding: 0 0.75em 0.75em 0.75em;">' +
            // Rules section
            '<div class="rules-section" style="margin-bottom: 1em; margin-left: 0.5em;">' +
            '<h4 style="margin: 0 0 0.5em 0; font-size: 1em;">Rules</h4>' +
            rulesHtml +
            '</div>' +

            // Properties table
            '<div class="properties-section" style="margin-bottom: 1em; margin-left: 0.5em;">' +
            '<h4 style="margin: 0 0 0.5em 0; font-size: 1em;">Properties</h4>' +
            '<table class="paperList" style="width: 100%; border-collapse: collapse; overflow: hidden;">' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Type</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eListType +
            jellyfinLinkHtml +
            '</td>' +
            '</tr>' +
            // Hide File property on user pages
            (!isUserPage ?
                '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
                '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">ID</td>' +
                '<td style="padding: 0.5em 0.75em; ">' + eId + '</td>' +
                '</tr>' :
                ''
            ) +
            // Hide Users property on user pages
            (!isUserPage ?
                '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
                '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Users</td>' +
                '<td style="padding: 0.5em 0.75em; ">' + eUserName + '</td>' +
                '</tr>' :
                ''
            ) +
            (!isUserPage && SmartLists.isSharedPlaylist(playlist) ?
                '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
                '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Listed users can manage</td>' +
                '<td style="padding: 0.5em 0.75em; ">' + (SmartLists.listedUsersCanManage(playlist) ? 'Yes, on their user page' : 'No, administrators only') + '</td>' +
                '</tr>' :
                ''
            ) +
            // Hide Created By property on user pages
            (!isUserPage ?
                '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
                '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Created By</td>' +
                '<td style="padding: 0.5em 0.75em; ">' + eCreatedBy + '</td>' +
                '</tr>' :
                ''
            ) +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Status</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eStatusDisplayText + '</td>' +
            '</tr>' +
            (!isCollection ?
                '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
                '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Visibility</td>' +
                '<td style="padding: 0.5em 0.75em; ">' + SmartLists.escapeHtml(isPublic) + '</td>' +
                '</tr>' :
                ''
            ) +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Media Types</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eMediaTypesDisplayText + '</td>' +
            '</tr>' +
            (playlist.IncludeExtras ?
                '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
                '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Include Extras</td>' +
                '<td style="padding: 0.5em 0.75em; ">Yes</td>' +
                '</tr>' :
                ''
            ) +
            (playlist.MatchAlternateVersions ?
                '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
                '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Match Alternate Versions</td>' +
                '<td style="padding: 0.5em 0.75em; ">Yes</td>' +
                '</tr>' :
                ''
            ) +
            (playlist.MinItems > 0 ?
                '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
                '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Min Items</td>' +
                '<td style="padding: 0.5em 0.75em; ">' + playlist.MinItems + '</td>' +
                '</tr>' :
                ''
            ) +
            (playlist.GroupIntoCollections ?
                '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
                '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Group Into Collections</td>' +
                '<td style="padding: 0.5em 0.75em; ">Yes</td>' +
                '</tr>' :
                ''
            ) +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Sort</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eSortName + '</td>' +
            '</tr>' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Random Group Selection</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eRandomGroupSelectionDisplay + '</td>' +
            '</tr>' +
            (!isCollection ?
                '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
                '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Bumpers</td>' +
                '<td style="padding: 0.5em 0.75em; ">' + eBumpersDisplay + '</td>' +
                '</tr>' : ''
            ) +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Max Items</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eMaxItems + '</td>' +
            '</tr>' +
            (!isCollection ?
                '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
                '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Max Playtime</td>' +
                '<td style="padding: 0.5em 0.75em; ">' + eMaxPlayTime + '</td>' +
                '</tr>' : ''
            ) +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Auto Refresh</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eAutoRefreshDisplay + '</td>' +
            '</tr>' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Refresh Schedule</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eScheduleDisplay + '</td>' +
            '</tr>' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Visibility Schedule</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eVisibilityScheduleDisplay + '</td>' +
            '</tr>' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Created</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eDateCreatedDisplay + '</td>' +
            '</tr>' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Custom Images</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + customImagesHtml + '</td>' +
            '</tr>' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Sort Title</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + (playlist.SortTitle ? SmartLists.escapeHtml(playlist.SortTitle) : 'Not set') + '</td>' +
            '</tr>' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Overview</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + (playlist.Overview ? SmartLists.escapeHtml(playlist.Overview) : 'Not set') + '</td>' +
            '</tr>' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Tags</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eTagsDisplayText + '</td>' +
            '</tr>' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Favorite</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eFavoriteDisplayText + '</td>' +
            '</tr>' +
            '</table>' +
            '</div>' +

            // Statistics table
            '<div class="statistics-section" style="margin-bottom: 1em; margin-left: 0.5em;">' +
            '<h4 style="margin: 0 0 0.5em 0; font-size: 1em;">Statistics</h4>' +
            '<table class="paperList" style="width: 100%; border-collapse: collapse; overflow: hidden;">' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Item Count</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + (itemCount !== null ? itemCount : 'N/A') + '</td>' +
            '</tr>' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Total Playtime</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + (eTotalRuntimeLong && playlist.TotalRuntimeMinutes && playlist.TotalRuntimeMinutes > 0 ? eTotalRuntimeLong : 'N/A') + '</td>' +
            '</tr>' +
            '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">' +
            '<td style="padding: 0.5em 0.75em; font-weight: bold; opacity: 0.8; width: 40%; border-right: 1px solid var(--jf-palette-divider);">Last Refreshed</td>' +
            '<td style="padding: 0.5em 0.75em; ">' + eLastRefreshDisplay + '</td>' +
            '</tr>' +
            '</table>' +
            '</div>' +

            // Action buttons
            '<div class="playlist-actions" style="margin-top: 1em; margin-left: 0.5em;">' +
            '<button is="emby-button" type="button" class="emby-button raised edit-playlist-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '">Edit</button>' +
            '<button is="emby-button" type="button" class="emby-button raised clone-playlist-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '">Clone</button>' +
            '<button is="emby-button" type="button" class="emby-button raised refresh-playlist-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '"' + 
            (isEnabled ? '' : ' disabled title="Cannot refresh disabled list. Enable the list first." style="opacity: 0.4; cursor: not-allowed;"') + '>Refresh</button>' +
            (showMissingItems ?
                '<button is="emby-button" type="button" class="emby-button raised missing-items-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '">Missing items</button>' :
                ''
            ) +
            (isEnabled ?
                '<button is="emby-button" type="button" class="emby-button raised disable-playlist-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '">Disable</button>' :
                '<button is="emby-button" type="button" class="emby-button raised enable-playlist-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '">Enable</button>'
            ) +
            '<button is="emby-button" type="button" class="emby-button raised convert-playlist-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '" data-target-type="' + (listType === 'Playlist' ? 'Collection' : 'Playlist') + '">Convert to ' + (listType === 'Playlist' ? 'Collection' : 'Playlist') + '</button>' +
            '<button is="emby-button" type="button" class="emby-button raised danger delete-playlist-btn" data-playlist-id="' + SmartLists.escapeHtmlAttribute(playlistId) + '" data-playlist-name="' + SmartLists.escapeHtmlAttribute(playlist.Name || '') + '">Delete</button>' +
            '</div>' +
            '</div>' +
            '</div>';
    };

    // ===== LOAD PLAYLIST LIST =====
    SmartLists.loadPlaylistList = async function (page) {
        const apiClient = SmartLists.getApiClient();
        const container = page.querySelector('#playlist-list-container');

        // Guard: Check if container exists
        if (!container) {
            console.error('SmartLists: Container #playlist-list-container not found');
            return;
        }

        // Prevent multiple simultaneous requests
        if (page._loadingPlaylists) {
            return;
        }

        // Set loading state BEFORE any async operations
        page._loadingPlaylists = true;

        // Disable search input while loading
        SmartLists.setSearchInputState(page, true, 'Loading lists...');

        container.innerHTML = '<p>Loading lists...</p>';

        try {
            // Note: apiClient.ajax() returns a fetch Response object (not parsed JSON)
            // So we need to check .ok and call .json() to get the actual data
            const response = await apiClient.ajax({
                type: "GET",
                url: apiClient.getUrl(SmartLists.ENDPOINTS.base),
                contentType: 'application/json'
            });

            if (!response.ok) {
                throw new Error('HTTP ' + response.status + ': ' + response.statusText);
            }

            const playlists = await response.json();
            let processedPlaylists = playlists;
            // Ensure playlists is an array
            if (!Array.isArray(processedPlaylists)) {
                console.warn('API returned non-array playlists data, converting to empty array');
                processedPlaylists = [];
            }

            // Store playlists data for filtering
            page._allPlaylists = processedPlaylists;

            // Preload all users to populate cache for user name resolution
            // Skip for user pages (admin-only endpoint)
            if (!SmartLists.IS_USER_PAGE) {
                try {
                    // Note: apiClient.ajax() returns a fetch Response object (not parsed JSON)
                    const usersResponse = await apiClient.ajax({
                        type: 'GET',
                        url: apiClient.getUrl(SmartLists.ENDPOINTS.users),
                        contentType: 'application/json'
                    });
                    
                    if (!usersResponse.ok) {
                        throw new Error('HTTP ' + usersResponse.status + ': ' + usersResponse.statusText);
                    }
                    
                    const users = await usersResponse.json();

                    // Build cache from all users for user name resolution
                    if (Array.isArray(users)) {
                        users.forEach(function (user) {
                            if (user.Id && user.Name) {
                                // Normalize GUID format when storing in cache
                                const normalizedId = normalizeUserId(user.Id);
                                userNameCache.set(normalizedId, user.Name);
                            }
                        });
                    }
                } catch (err) {
                    console.error('Error preloading users:', err);
                    // Continue even if user preload fails
                }
            }

            try {
                // Populate user filter dropdown (skip on user pages - users only see their own lists)
                if (SmartLists.populateUserFilter && !SmartLists.IS_USER_PAGE) {
                    await SmartLists.populateUserFilter(page, processedPlaylists);
                }
            } catch (err) {
                console.error('Error populating user filter:', err);
                // Continue even if user filter fails
            }

            if (processedPlaylists && processedPlaylists.length > 0) {
                // Apply all filters and sorting and display results
                const filteredPlaylists = SmartLists.applyAllFiltersAndSort ? SmartLists.applyAllFiltersAndSort(page, processedPlaylists) : processedPlaylists;

                // Count playlists and collections based on Type
                const totalPlaylists = processedPlaylists.length;
                const filteredCount = filteredPlaylists.length;
                const playlistCount = processedPlaylists.filter(function (p) { return p.Type === 'Playlist' || !p.Type; }).length;
                const collectionCount = processedPlaylists.filter(function (p) { return p.Type === 'Collection'; }).length;

                let html = '';

                // Add bulk actions container after summary
                const summaryText = SmartLists.generateSummaryText ? SmartLists.generateSummaryText(totalPlaylists, playlistCount, collectionCount, filteredCount, null) : '';
                html += SmartLists.generateBulkActionsHTML ? SmartLists.generateBulkActionsHTML(summaryText) : '';

                // Process filtered playlists sequentially to resolve usernames
                for (let i = 0; i < filteredPlaylists.length; i++) {
                    const playlist = filteredPlaylists[i];
                    // Resolve username first
                    // Determine list type

                    // Resolve user name (both playlists and collections have a User/owner)
                    let resolvedUserName = await SmartLists.resolveUsername(apiClient, playlist);

                    // Resolve CreatedBy username
                    let createdByUserName = 'Unknown';
                    if (playlist.CreatedByUserId) {
                        createdByUserName = await SmartLists.resolveUserIdToName(apiClient, playlist.CreatedByUserId) || 'Unknown';
                    }

                    // Generate detailed rules display using helper function
                    const rulesHtml = await SmartLists.generateRulesHtml(playlist, apiClient);

                    // Use helper function to generate playlist HTML (DRY)
                    html += SmartLists.generatePlaylistCardHtml(playlist, rulesHtml, resolvedUserName, createdByUserName);
                }
                container.innerHTML = html;

                // Restore expand states from localStorage
                if (SmartLists.restorePlaylistExpandStates) {
                    SmartLists.restorePlaylistExpandStates(page);
                }

                // Update expand all button text based on current states
                if (SmartLists.updateExpandAllButtonText) {
                    SmartLists.updateExpandAllButtonText(page);
                }

                // Update bulk actions visibility and state
                if (SmartLists.updateBulkActionsVisibility) {
                    SmartLists.updateBulkActionsVisibility(page);
                }
            } else {
                container.innerHTML = '<div class="inputContainer"><p>No lists found.</p></div>';
            }

        } catch (err) {
            const errorMessage = SmartLists.displayApiError ? SmartLists.displayApiError(err, 'Failed to load playlists') : (err.message || 'Failed to load playlists');
            container.innerHTML = '<div class="inputContainer"><p style="color: var(--jf-palette-error-main);">' + SmartLists.escapeHtml(errorMessage) + '</p></div>';
        } finally {
            // Always re-enable search input and clear loading flag
            SmartLists.setSearchInputState(page, false);
            page._loadingPlaylists = false;
        }
    };

})(window.SmartLists = window.SmartLists || {});
