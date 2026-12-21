(function (SmartLists) {
    'use strict';

    // Initialize namespace if it doesn't exist
    if (!window.SmartLists) {
        window.SmartLists = {};
        SmartLists = window.SmartLists;
    }

    // ===== SAFE SORT BOX ADDITION =====
    // Helper to safely add a sort box, handling race conditions with config-sorts.js loading
    SmartLists.safeAddSortBox = function(page, sortData, retryCount) {
        retryCount = retryCount || 0;
        const maxRetries = 10;
        const retryDelay = 100; // ms

        if (typeof SmartLists.addSortBox === 'function') {
            SmartLists.addSortBox(page, sortData);
        } else if (retryCount < maxRetries) {
            // config-sorts.js hasn't loaded yet, retry after a short delay
            setTimeout(function() {
                SmartLists.safeAddSortBox(page, sortData, retryCount + 1);
            }, retryDelay);
        } else {
            console.warn('SmartLists: addSortBox function not available after retries. config-sorts.js may not have loaded.');
        }
    };

    // ===== PAGE INITIALIZATION =====
    SmartLists.initPage = function (page) {
        if (SmartLists.setPageContext) {
            SmartLists.setPageContext(page);
        }

        page._initializationInProgress = false;

        // Check if this specific page is already initialized
        if (page._pageInitialized) {
            return;
        }
        page._pageInitialized = true;

        // Reset loading state to prevent stuck "Loading..." from previous page loads
        page._loadingPlaylists = false;

        SmartLists.applyCustomStyles(page);

        // Show loading state
        const userSelect = page.querySelector('#playlistUser');
        if (userSelect) {
            userSelect.innerHTML = '<option value="">Loading users...</option>';
        }

        // Disable form submission until initialization is complete
        const submitBtn = page.querySelector('#submitBtn');
        if (submitBtn) {
            submitBtn.disabled = true;
            submitBtn.textContent = 'Loading...';
        }

        // Build array of async initialization tasks
        var initTasks = [
            SmartLists.populateStaticSelects(page), // Make synchronous function async
            SmartLists.loadAndPopulateFields()
        ];
        
        // Only load users and configuration on admin pages
        if (!SmartLists.IS_USER_PAGE) {
            initTasks.push(SmartLists.loadUsers(page));
            initTasks.push(SmartLists.loadAllowedUsersMultiSelect(page));
        } else {
            // On user pages, load capabilities to determine what they can create
            if (SmartLists.loadUserCapabilities) {
                initTasks.push(SmartLists.loadUserCapabilities());
            }
        }

        // Coordinate all async initialization
        Promise.all(initTasks).then(function () {
            // All async operations completed successfully
            const rulesContainer = page.querySelector('#rules-container');
            if (rulesContainer.children.length === 0) {
                SmartLists.createInitialLogicGroup(page);
            } else {
                // Re-initialize existing rules to ensure event listeners are properly attached
                SmartLists.reinitializeExistingRules(page);
            }

            if (SmartLists.initTemplatePicker) {
                SmartLists.initTemplatePicker(page);
            }

            // Enable form submission
            const editState = SmartLists.getPageEditState(page);
            const submitBtn = page.querySelector('#submitBtn');
            if (submitBtn) {
                submitBtn.disabled = false;
                submitBtn.textContent = editState.editMode ? 'Update Playlist' : 'Create Playlist';
            }

            // Populate form defaults if we're on the create tab and not in edit mode
            const currentTab = SmartLists.getCurrentTab();
            if (currentTab === 'create' && !editState.editMode) {
                // On user pages, always use Playlist type (no configuration needed)
                if (SmartLists.IS_USER_PAGE) {
                    SmartLists.setElementValue(page, '#listType', 'Playlist');
                    SmartLists.handleListTypeChange(page);
                    SmartLists.populateFormDefaults(page);
                } else {
                    // Admin page: Set default list type from configuration
                    const apiClient = SmartLists.getApiClient();
                    apiClient.getPluginConfiguration(SmartLists.getPluginId()).then(function (config) {
                        SmartLists.setElementValue(page, '#listType', config.DefaultListType || 'Playlist');
                        SmartLists.handleListTypeChange(page);
                        SmartLists.populateFormDefaults(page);
                    }).catch(function () {
                        SmartLists.setElementValue(page, '#listType', 'Playlist');
                        SmartLists.handleListTypeChange(page);
                        SmartLists.populateFormDefaults(page);
                    });
                }
            }
        }).catch(function (error) {
            console.error('Error during page initialization:', error);
            SmartLists.showNotification('Some configuration options failed to load. Please refresh the page.');

            // Still enable form submission even if some things failed
            const editState = SmartLists.getPageEditState(page);
            const submitBtn = page.querySelector('#submitBtn');
            if (submitBtn) {
                submitBtn.disabled = false;
                submitBtn.textContent = editState.editMode ? 'Update Playlist' : 'Create Playlist';
            }
        });

        // Set up event listeners (these don't depend on async operations)
        SmartLists.setupEventListeners(page);

        // Set up navigation functionality
        SmartLists.setupNavigation(page);

        // Load configuration (only on admin pages - user pages don't have settings tab)
        if (!SmartLists.IS_USER_PAGE) {
            SmartLists.loadConfiguration(page);
        }
    };

    // ===== STATIC SELECTS POPULATION =====
    SmartLists.populateStaticSelects = function (page) {
        // Initialize page elements (media types, schedules, sorts)
        SmartLists.initializePageElements(page);

        // Populate all common selectors dynamically (DRY principle) - using safe DOM manipulation
        const scheduleTimeElement = page.querySelector('#scheduleTime');
        if (scheduleTimeElement) {
            SmartLists.populateSelectElement(scheduleTimeElement, SmartLists.generateTimeOptions('00:00')); // Default to midnight
        }

        const defaultScheduleTimeElement = page.querySelector('#defaultScheduleTime');
        if (defaultScheduleTimeElement) {
            SmartLists.populateSelectElement(defaultScheduleTimeElement, SmartLists.generateTimeOptions('00:00')); // Default to midnight
        }

        const autoRefreshElement = page.querySelector('#autoRefreshMode');
        if (autoRefreshElement) {
            SmartLists.populateSelectElement(autoRefreshElement, SmartLists.generateAutoRefreshOptions('OnLibraryChanges'));
        }

        const defaultAutoRefreshElement = page.querySelector('#defaultAutoRefresh');
        if (defaultAutoRefreshElement) {
            SmartLists.populateSelectElement(defaultAutoRefreshElement, SmartLists.generateAutoRefreshOptions('OnLibraryChanges'));
        }

        const scheduleTriggerElement = page.querySelector('#scheduleTrigger');
        if (scheduleTriggerElement) {
            SmartLists.populateSelectElement(scheduleTriggerElement, SmartLists.generateScheduleTriggerOptions('', true)); // Include "No schedule"
        }

        const defaultScheduleTriggerElement = page.querySelector('#defaultScheduleTrigger');
        if (defaultScheduleTriggerElement) {
            SmartLists.populateSelectElement(defaultScheduleTriggerElement, SmartLists.generateScheduleTriggerOptions('', true)); // Include "No schedule"

            // Add event listener to update containers when trigger changes
            defaultScheduleTriggerElement.addEventListener('change', function () {
                SmartLists.updateDefaultScheduleContainers(page, this.value);
            });
        }

        // Populate default schedule option dropdowns
        const defaultScheduleDayOfWeekElement = page.querySelector('#defaultScheduleDayOfWeek');
        if (defaultScheduleDayOfWeekElement) {
            SmartLists.populateSelectElement(defaultScheduleDayOfWeekElement, SmartLists.generateDayOfWeekOptions('0')); // Default Sunday
        }

        const defaultScheduleDayOfMonthElement = page.querySelector('#defaultScheduleDayOfMonth');
        if (defaultScheduleDayOfMonthElement) {
            SmartLists.populateSelectElement(defaultScheduleDayOfMonthElement, SmartLists.generateDayOfMonthOptions('1')); // Default 1st
        }

        const defaultScheduleMonthElement = page.querySelector('#defaultScheduleMonth');
        if (defaultScheduleMonthElement) {
            SmartLists.populateSelectElement(defaultScheduleMonthElement, SmartLists.generateMonthOptions('1')); // Default January
        }

        const defaultScheduleIntervalElement = page.querySelector('#defaultScheduleInterval');
        if (defaultScheduleIntervalElement) {
            SmartLists.populateSelectElement(defaultScheduleIntervalElement, SmartLists.generateIntervalOptions('00:15:00')); // Default 15 minutes
        }

        // Populate sort options (legacy format for backward compatibility)
        const SORT_OPTIONS_LEGACY = SmartLists.SORT_OPTIONS.map(function (opt) { return { Value: opt.value, Label: opt.label }; });
        const SORT_ORDER_OPTIONS_LEGACY = SmartLists.SORT_ORDER_OPTIONS.map(function (opt) { return { Value: opt.value, Label: opt.label }; });

        const defaultSortBySetting = page.querySelector('#defaultSortBy');
        const defaultSortOrderSetting = page.querySelector('#defaultSortOrder');
        const defaultIgnoreArticlesContainer = page.querySelector('#defaultIgnoreArticlesContainer');
        const defaultIgnoreArticlesCheckbox = page.querySelector('#defaultIgnoreArticles');

        if (defaultSortBySetting && defaultSortBySetting.children.length === 0) {
            SmartLists.populateSelect(defaultSortBySetting, SORT_OPTIONS_LEGACY, 'Name');
        }
        if (defaultSortOrderSetting && defaultSortOrderSetting.children.length === 0) {
            SmartLists.populateSelect(defaultSortOrderSetting, SORT_ORDER_OPTIONS_LEGACY, 'Ascending');
        }

        // Populate the Default Media Types multi-select (Settings tab, admin page only)
        const defaultMediaTypesContainer = page.querySelector('#defaultMediaTypesMultiSelect');
        if (defaultMediaTypesContainer) {
            SmartLists.initializeMultiSelect(page, {
                containerId: 'defaultMediaTypesMultiSelect',
                displayId: 'defaultMediaTypesMultiSelectDisplay',
                dropdownId: 'defaultMediaTypesMultiSelectDropdown',
                optionsId: 'defaultMediaTypesMultiSelectOptions',
                placeholderText: 'None (default)',
                checkboxClass: 'default-media-types-checkbox',
                onChange: null
            });
            SmartLists.loadItemsIntoMultiSelect(
                page,
                'defaultMediaTypesMultiSelect',
                SmartLists.mediaTypes,
                'default-media-types-checkbox',
                function (item) { return item.Label; },
                function (item) { return item.Value; }
            );
        }

        // Add event listener to show/hide ignore articles checkbox based on sort selection
        if (defaultSortBySetting && defaultIgnoreArticlesContainer) {
            defaultSortBySetting.addEventListener('change', function () {
                const showCheckbox = (this.value === 'Name' || this.value === 'SeriesName');
                defaultIgnoreArticlesContainer.style.display = showCheckbox ? '' : 'none';
                if (!showCheckbox && defaultIgnoreArticlesCheckbox) {
                    defaultIgnoreArticlesCheckbox.checked = false;
                }
            });
        }

        // Add default sort option when creating a new playlist (not in edit mode)
        const editState = SmartLists.getPageEditState(page);
        if (!editState.editMode) {
            // On user pages, skip loading plugin configuration (admin-only)
            if (SmartLists.IS_USER_PAGE) {
                // Use default values for user pages
                const sortsContainer = page.querySelector('#sorts-container');
                if (sortsContainer && sortsContainer.querySelectorAll('.sort-box').length === 0) {
                    SmartLists.safeAddSortBox(page, { SortBy: 'NoOrder', SortOrder: 'Ascending' });
                }
                return Promise.resolve();
            }

            const apiClient = SmartLists.getApiClient();

            // Suffix initialization removed - allow blank values

            return apiClient.getPluginConfiguration(SmartLists.getPluginId()).then(function (config) {
                const sortsContainer = page.querySelector('#sorts-container');
                if (sortsContainer && sortsContainer.querySelectorAll('.sort-box').length === 0) {
                    SmartLists.safeAddSortBox(page, { SortBy: config.DefaultSortBy || 'NoOrder', SortOrder: config.DefaultSortOrder || 'Ascending' });
                }
            }).catch(function () {
                // Fallback to default values if config load fails
                const sortsContainer = page.querySelector('#sorts-container');
                if (sortsContainer && sortsContainer.querySelectorAll('.sort-box').length === 0) {
                    SmartLists.safeAddSortBox(page, { SortBy: 'NoOrder', SortOrder: 'Ascending' });
                }
            });
        }

        // Suffix initialization removed - allow blank values

        // Return resolved promise (synchronous path when not adding default sort)
        return Promise.resolve();
    };

    // ===== PAGE ELEMENTS INITIALIZATION =====
    SmartLists.initializePageElements = function (page) {
        // Generate media type checkboxes from the mediaTypes array
        SmartLists.generateMediaTypeCheckboxes(page);

        // Initialize schedule system
        if (SmartLists.initializeScheduleSystem) {
            SmartLists.initializeScheduleSystem(page);
        }

        // Initialize sort system
        if (SmartLists.initializeSortSystem) {
            SmartLists.initializeSortSystem(page);
        }

        // Initialize metadata tag input
        if (SmartLists.initMetadataTagsInput) {
            SmartLists.initMetadataTagsInput(page, []);
        }
    };

    // ===== MEDIA TYPE DEPENDENT UI UPDATES =====
    // Batch update function for all media type changes
    // Order matters: repopulate fields first (may invalidate), then sync dependent UI
    SmartLists.applyMediaTypeDependentUpdates = function (page) {
        // 0) Sync the "Match by members" toggle first - hiding it unchecks the
        // checkbox, which feeds the container-metadata field gating below
        if (SmartLists.updateMatchByMembersVisibility) {
            SmartLists.updateMatchByMembersVisibility(page);
        }

        // 1) Re-populate fields (may invalidate current selections)
        if (SmartLists.updateAllFieldSelects) {
            SmartLists.updateAllFieldSelects(page);
        }

        // 2) Re-sync dependent UI for all rules
        if (SmartLists.updateAllUserSelectorVisibility) {
            SmartLists.updateAllUserSelectorVisibility(page);
        }
        if (SmartLists.updateAllNextUnwatchedOptionsVisibility) {
            SmartLists.updateAllNextUnwatchedOptionsVisibility(page);
        }
        if (SmartLists.updateAllCollectionsOptionsVisibility) {
            SmartLists.updateAllCollectionsOptionsVisibility(page);
        }
        if (SmartLists.updateAllTagsOptionsVisibility) {
            SmartLists.updateAllTagsOptionsVisibility(page);
        }
        if (SmartLists.updateAllStudiosOptionsVisibility) {
            SmartLists.updateAllStudiosOptionsVisibility(page);
        }
        if (SmartLists.updateAllGenresOptionsVisibility) {
            SmartLists.updateAllGenresOptionsVisibility(page);
        }
        if (SmartLists.updateAllIsFavoriteOptionsVisibility) {
            SmartLists.updateAllIsFavoriteOptionsVisibility(page);
        }
        if (SmartLists.updateAllAudioLanguagesOptionsVisibility) {
            SmartLists.updateAllAudioLanguagesOptionsVisibility(page);
        }

        // 3) Update sort options visibility based on media types
        if (SmartLists.updateAllSortOptionsVisibility) {
            SmartLists.updateAllSortOptionsVisibility(page);
        }
        if (SmartLists.syncRandomGroupSelectionUI) {
            SmartLists.syncRandomGroupSelectionUI(page);
        }

        // 4) Update Include Extras checkbox visibility based on media types
        if (SmartLists.updateIncludeExtrasVisibility) {
            SmartLists.updateIncludeExtrasVisibility(page);
        }

        // 5) Update Match alternate versions checkbox visibility based on media types
        if (SmartLists.updateMatchAlternateVersionsVisibility) {
            SmartLists.updateMatchAlternateVersionsVisibility(page);
        }
    };

    // ===== MEDIA TYPE CHECKBOXES GENERATION =====
    SmartLists.generateMediaTypeCheckboxes = function (page) {
        const container = page.querySelector('#mediaTypesMultiSelect');
        if (!container) return;

        // Debounce timer and AbortController for media type updates (shared per page)
        page._mediaTypeUpdateTimer = page._mediaTypeUpdateTimer || null;

        // Create AbortController for media type checkbox listeners
        if (page._mediaTypeAbortController) {
            page._mediaTypeAbortController.abort();
        }
        page._mediaTypeAbortController = SmartLists.createAbortController();

        // Generate media types array filtered by list type
        if (!SmartLists.mediaTypes || !Array.isArray(SmartLists.mediaTypes)) {
            console.error('SmartLists.mediaTypes is not available');
            return;
        }

        // Get list type to filter media types
        const listType = SmartLists.getElementValue(page, '#listType', 'Playlist');
        const isCollection = listType === 'Collection';

        // Filter media types based on list type
        const availableMediaTypes = SmartLists.mediaTypes.filter(function (mediaType) {
            // Skip collection-only media types for playlists
            return !(mediaType.CollectionOnly && !isCollection);
        });

        // Initialize multi-select component
        SmartLists.initializeMultiSelect(page, {
            containerId: 'mediaTypesMultiSelect',
            displayId: 'mediaTypesMultiSelectDisplay',
            dropdownId: 'mediaTypesMultiSelectDropdown',
            optionsId: 'mediaTypesMultiSelectOptions',
            placeholderText: 'Select media types...',
            checkboxClass: 'media-type-multi-select-checkbox',
            onChange: function (selectedValues) {
                // Skip processing if we're programmatically setting media types (e.g., during clone/edit)
                if (page._skipMediaTypeChangeHandlers) {
                    return;
                }

                // Clear any pending update
                if (page._mediaTypeUpdateTimer) {
                    clearTimeout(page._mediaTypeUpdateTimer);
                }

                // Schedule batched update after debounce delay
                page._mediaTypeUpdateTimer = setTimeout(function () {
                    SmartLists.applyMediaTypeDependentUpdates(page);
                    page._mediaTypeUpdateTimer = null;
                }, SmartLists.MEDIA_TYPE_UPDATE_DEBOUNCE_MS || 200);
            }
        });

        // Load media types into multi-select
        SmartLists.loadItemsIntoMultiSelect(
            page,
            'mediaTypesMultiSelect',
            availableMediaTypes,
            'media-type-multi-select-checkbox',
            function (item) { return item.Label; },
            function (item) { return item.Value; }
        );

        // Update display after loading
        SmartLists.updateMultiSelectDisplay(page, 'mediaTypesMultiSelect', 'Select media types...', 'media-type-multi-select-checkbox');
    };

    // ===== FORM DEFAULTS POPULATION (DRY) =====
    // Helper function to apply all form defaults from config
    SmartLists.applyFormDefaults = function (page, config) {
        // clearForm's async config fetch can resolve after a subsequent edit/clone
        // populate - never clobber a form that is no longer blank
        if (SmartLists.getElementValue(page, '#playlistName', '')) {
            return;
        }
        // Set default list type
        SmartLists.setElementValue(page, '#listType', config.DefaultListType || 'Playlist');
        SmartLists.handleListTypeChange(page);

        // Pre-select default media types. Collection-only types are skipped
        // automatically for playlists - their checkboxes don't exist after
        // handleListTypeChange regenerated the multi-select for the list type.
        if (config.DefaultMediaTypes && Array.isArray(config.DefaultMediaTypes) && config.DefaultMediaTypes.length > 0) {
            SmartLists.setSelectedItems(page, 'mediaTypesMultiSelect', config.DefaultMediaTypes, 'media-type-multi-select-checkbox', 'Select media types...');
            // setSelectedItems doesn't fire change handlers - re-sync dependent UI explicitly
            SmartLists.applyMediaTypeDependentUpdates(page);
        }

        // Set default values for Max Items and Max Playtime
        const defaultMaxItems = config.DefaultMaxItems !== undefined && config.DefaultMaxItems !== null ? config.DefaultMaxItems : 500;
        SmartLists.setElementValue(page, '#playlistMaxItems', defaultMaxItems);

        const defaultMaxPlayTimeMinutes = config.DefaultMaxPlayTimeMinutes !== undefined && config.DefaultMaxPlayTimeMinutes !== null ? config.DefaultMaxPlayTimeMinutes : 0;
        SmartLists.setElementValue(page, '#playlistMaxPlayTimeMinutes', defaultMaxPlayTimeMinutes);

        // Set default auto refresh mode
        SmartLists.setElementValue(page, '#autoRefreshMode', config.DefaultAutoRefresh || 'OnLibraryChanges');

        // Set default public/enabled/extras checkboxes
        SmartLists.setElementChecked(page, '#playlistIsPublic', config.DefaultMakePublic || false);
        SmartLists.setElementChecked(page, '#playlistListedUsersCanManage', false);
        SmartLists.setElementChecked(page, '#playlistIncludeExtras', false);
        SmartLists.setElementChecked(page, '#matchByMembers', false);
        SmartLists.setElementChecked(page, '#matchAlternateVersions', false);
        SmartLists.setElementChecked(page, '#groupIntoCollections', false);
        // Cache the resolved default so template application can read it even
        // after the field has been edited (e.g. by a previous template)
        page._defaultMinItems = SmartLists.getDefaultMinItems(config);
        SmartLists.setElementValue(page, '#playlistMinItems', page._defaultMinItems);
        SmartLists.setElementChecked(page, '#playlistIsEnabled', true); // Default to enabled

        // Reinitialize schedule system
        if (typeof SmartLists.initializeScheduleSystem === 'function') {
            SmartLists.initializeScheduleSystem(page);
        }

        // Reinitialize visibility schedule system
        if (typeof SmartLists.initializeVisibilityScheduleSystem === 'function') {
            SmartLists.initializeVisibilityScheduleSystem(page);
        }

        // Apply default schedule if configured
        if (SmartLists.applyDefaultScheduleFromConfig) {
            SmartLists.applyDefaultScheduleFromConfig(page, config);
        }

        // Reinitialize sort system with defaults
        if (typeof SmartLists.initializeSortSystem === 'function') {
            SmartLists.initializeSortSystem(page);
        }
        const sortsContainer = page.querySelector('#sorts-container');
        if (sortsContainer && sortsContainer.querySelectorAll('.sort-box').length === 0) {
            SmartLists.safeAddSortBox(page, { SortBy: config.DefaultSortBy || 'NoOrder', SortOrder: config.DefaultSortOrder || 'Ascending' });
        }

        // Reset user dropdown to currently logged-in user
        const userSelect = page.querySelector('#playlistUser');
        if (userSelect) {
            userSelect.value = '';
            if (SmartLists.setAllUsersSelected) {
                SmartLists.setAllUsersSelected(page, false);
            }
            SmartLists.setCurrentUserAsDefault(page);
        }

        if (SmartLists.renderAdvancedSummaryFromForm) {
            SmartLists.renderAdvancedSummaryFromForm(page);
        }
    };

    // Fallback defaults when config fails to load
    SmartLists.applyFallbackDefaults = function (page) {
        // Same stale-async-resolve protection as applyFormDefaults
        if (SmartLists.getElementValue(page, '#playlistName', '')) {
            return;
        }
        SmartLists.setElementValue(page, '#listType', 'Playlist');
        SmartLists.handleListTypeChange(page);
        SmartLists.setElementValue(page, '#playlistMaxItems', 500);
        SmartLists.setElementValue(page, '#playlistMaxPlayTimeMinutes', 0);
        SmartLists.setElementValue(page, '#autoRefreshMode', 'OnLibraryChanges');
        SmartLists.setElementChecked(page, '#playlistIsPublic', false);
        SmartLists.setElementChecked(page, '#playlistListedUsersCanManage', false);
        SmartLists.setElementChecked(page, '#playlistIncludeExtras', false);
        SmartLists.setElementChecked(page, '#matchByMembers', false);
        SmartLists.setElementChecked(page, '#matchAlternateVersions', false);
        SmartLists.setElementChecked(page, '#groupIntoCollections', false);
        page._defaultMinItems = SmartLists.getDefaultMinItems(null);
        SmartLists.setElementValue(page, '#playlistMinItems', page._defaultMinItems);
        SmartLists.setElementChecked(page, '#playlistIsEnabled', true);

        // Reinitialize schedule system with fallback defaults
        if (typeof SmartLists.initializeScheduleSystem === 'function') {
            SmartLists.initializeScheduleSystem(page);
        }

        // Reinitialize visibility schedule system with fallback defaults
        if (typeof SmartLists.initializeVisibilityScheduleSystem === 'function') {
            SmartLists.initializeVisibilityScheduleSystem(page);
        }

        // Reinitialize sort system with fallback defaults
        if (typeof SmartLists.initializeSortSystem === 'function') {
            SmartLists.initializeSortSystem(page);
        }
        const sortsContainer = page.querySelector('#sorts-container');
        if (sortsContainer && sortsContainer.querySelectorAll('.sort-box').length === 0) {
            SmartLists.safeAddSortBox(page, { SortBy: 'NoOrder', SortOrder: 'Ascending' });
        }

        if (SmartLists.renderAdvancedSummaryFromForm) {
            SmartLists.renderAdvancedSummaryFromForm(page);
        }
    };

    SmartLists.populateFormDefaults = function (page) {
        // On user pages, skip loading plugin configuration (admin-only)
        if (SmartLists.IS_USER_PAGE) {
            SmartLists.applyFallbackDefaults(page);
            return;
        }

        const apiClient = SmartLists.getApiClient();
        apiClient.getPluginConfiguration(SmartLists.getPluginId()).then(function (config) {
            SmartLists.applyFormDefaults(page, config);
        }).catch(function () {
            SmartLists.applyFallbackDefaults(page);
        });
    };

    // ===== USER LOADING =====
    SmartLists.loadUsers = async function (page) {
        const apiClient = SmartLists.getApiClient();
        const userSelect = page.querySelector('#playlistUser');
        const multiSelectContainer = page.querySelector('#playlistUserMultiSelect');

        if (!userSelect && !multiSelectContainer) {
            console.warn('SmartLists.loadUsers: #playlistUser or #playlistUserMultiSelect element not found');
            return;
        }

        try {
            const response = await apiClient.ajax({
                type: "GET",
                url: apiClient.getUrl(SmartLists.ENDPOINTS.users),
                contentType: 'application/json'
            });

            if (!response.ok) {
                const errorText = await response.text();
                throw new Error(`Failed to load users: ${errorText || response.statusText}`);
            }

            const users = await response.json();

            // Detect list type
            const listType = SmartLists.getElementValue(page, '#listType', 'Playlist');
            const isCollection = listType === 'Collection';

            if (isCollection) {
                // Collections: populate single select
                if (userSelect) {
                    userSelect.innerHTML = '';
                    users.forEach(function (user) {
                        const option = document.createElement('option');
                        option.value = user.Id;
                        option.textContent = user.Name;
                        userSelect.appendChild(option);
                    });
                    // Check for pending collection user ID (from edit/clone mode)
                    if (page._pendingCollectionUserId) {
                        SmartLists.setUserIdValueWithRetry(page, page._pendingCollectionUserId);
                        page._pendingCollectionUserId = null; // Clear after use
                    } else {
                        // Repopulating the options auto-selects the first user; clear it so
                        // setCurrentUserAsDefault's edit-mode guard doesn't mistake it for
                        // an intentional selection (e.g. Clear Form while editing)
                        userSelect.value = '';
                        // Set current user as default for new collections
                        SmartLists.setCurrentUserAsDefault(page);
                    }
                }
            } else {
                // Playlists: populate multi-select component
                if (multiSelectContainer && SmartLists.loadUsersIntoMultiSelect) {
                    SmartLists.loadUsersIntoMultiSelect(page, users);
                    // Initialize multi-select component
                    if (SmartLists.initializeUserMultiSelect) {
                        SmartLists.initializeUserMultiSelect(page);
                    }

                    // Check if there are pending userIds to set (from edit/clone mode)
                    if (page._pendingAllUsers && SmartLists.setAllUsersSelected) {
                        SmartLists.setAllUsersSelected(page, true);
                        delete page._pendingAllUsers; // Consumed - the checkbox now carries the state
                    } else if (page._pendingUserIds && Array.isArray(page._pendingUserIds) && page._pendingUserIds.length > 0) {
                        // Use setTimeout to ensure checkboxes are fully rendered
                        setTimeout(function () {
                            if (SmartLists.setSelectedUserIds) {
                                SmartLists.setSelectedUserIds(page, page._pendingUserIds);
                            }
                            // Don't clear pending userIds immediately - keep it for subsequent loadUsers calls
                            // It will be cleared when form is submitted or reset
                        }, 0);
                    } else {
                        // Check if checkboxes already have selections before defaulting to current user
                        const checkboxes = page.querySelectorAll('#userMultiSelectOptions .user-multi-select-checkbox:checked');
                        const allUsersSelected = SmartLists.isAllUsersSelected && SmartLists.isAllUsersSelected(page);
                        if (checkboxes.length === 0 && !allUsersSelected) {
                            // Set current user as default (only if not in edit/clone mode)
                            SmartLists.setCurrentUserAsDefault(page);
                        }
                    }
                }
            }
        } catch (err) {
            console.error('Error loading users:', err);
            const errorMessage = err.message || 'Failed to load users. Please refresh the page.';

            // Show error in single-select (collections)
            if (userSelect) {
                userSelect.innerHTML = '<option value="">Error loading users</option>';
            }

            // Show error in multi-select (playlists)
            const multiSelectContainer = page.querySelector('#playlistUserMultiSelect');
            if (multiSelectContainer) {
                const options = page.querySelector('#userMultiSelectOptions');
                if (options) {
                    options.innerHTML = '<div class="multi-select-option" style="padding: 0.5em; color: var(--jf-palette-error-main);">Error: ' + SmartLists.escapeHtml(errorMessage) + '</div>';
                }
                const display = page.querySelector('#userMultiSelectDisplay');
                if (display) {
                    const placeholder = display.querySelector('.multi-select-placeholder');
                    if (placeholder) {
                        placeholder.textContent = 'Error loading users';
                        placeholder.style.color = 'var(--jf-palette-error-main)';
                        placeholder.style.display = 'inline';
                    }
                }
            }

            if (SmartLists.showNotification) {
                SmartLists.showNotification('Failed to load users. Please refresh the page.', 'error');
            }
        }
    };

    /**
     * Load users for the allowed users multi-select in Settings tab
     */
    SmartLists.loadAllowedUsersMultiSelect = async function (page) {
        const apiClient = SmartLists.getApiClient();
        const container = page.querySelector('#allowedUsersMultiSelect');

        if (!container) {
            return;
        }

        try {
            const response = await apiClient.ajax({
                type: "GET",
                url: apiClient.getUrl(SmartLists.ENDPOINTS.users),
                contentType: 'application/json'
            });

            if (!response.ok) {
                const errorText = await response.text();
                throw new Error(`Failed to load users: ${errorText || response.statusText}`);
            }

            const users = await response.json();

            // Initialize the multi-select component
            if (SmartLists.initializeMultiSelect) {
                SmartLists.initializeMultiSelect(page, {
                    containerId: 'allowedUsersMultiSelect',
                    displayId: 'allowedUsersMultiSelectDisplay',
                    dropdownId: 'allowedUsersMultiSelectDropdown',
                    optionsId: 'allowedUsersMultiSelectOptions',
                    placeholderText: 'All users (default)',
                    checkboxClass: 'allowed-users-checkbox',
                    onChange: null
                });
            }

            // Load users into the multi-select
            if (SmartLists.loadItemsIntoMultiSelect) {
                SmartLists.loadItemsIntoMultiSelect(
                    page,
                    'allowedUsersMultiSelect',
                    users,
                    'allowed-users-checkbox',
                    function (user) { return user.Name || user.Username || user.Id; },
                    function (user) { return user.Id; }
                );
            }
            
            // Apply any pending selections that were stored before the multi-select was ready
            if (page._pendingAllowedUserPageUsers && SmartLists.setSelectedItems) {
                SmartLists.setSelectedItems(
                    page, 
                    'allowedUsersMultiSelect', 
                    page._pendingAllowedUserPageUsers, 
                    'allowed-users-checkbox', 
                    'All users (default)'
                );
                // Clear the pending data once applied
                delete page._pendingAllowedUserPageUsers;
            }
        } catch (err) {
            console.error('Error loading allowed users:', err);
            const errorMessage = err.message || 'Failed to load users. Please refresh the page.';
            
            const options = page.querySelector('#allowedUsersMultiSelectOptions');
            if (options) {
                options.innerHTML = '<div class="multi-select-option" style="padding: 0.5em; color: var(--jf-palette-error-main);">Error: ' + SmartLists.escapeHtml(errorMessage) + '</div>';
            }
            const display = page.querySelector('#allowedUsersMultiSelectDisplay');
            if (display) {
                const placeholder = display.querySelector('.multi-select-placeholder');
                if (placeholder) {
                    placeholder.textContent = 'Error loading users';
                    placeholder.style.color = 'var(--jf-palette-error-main)';
                }
            }
        }
    };

    // ===== NAVIGATION =====
    SmartLists.getCurrentTab = function () {
        const hash = window.location.hash;
        const match = hash.match(/[?&]tab=([^&]*)/);
        return match ? decodeURIComponent(match[1]) : 'create';
    };

    SmartLists.updateUrl = function (tabId) {
        let hash = window.location.hash;
        let newHash;

        // Ensure hash starts with # for proper parsing by getCurrentTab
        if (!hash) {
            hash = '#';
        }

        if (hash.includes('tab=')) {
            // Replace existing tab parameter
            newHash = hash.replace(/([?&])tab=[^&]*/, '$1tab=' + encodeURIComponent(tabId));
        } else {
            // Add tab parameter
            const separator = hash.includes('?') ? '&' : '?';
            newHash = hash + separator + 'tab=' + encodeURIComponent(tabId);
        }

        window.history.replaceState({}, '', window.location.pathname + window.location.search + newHash);
    };

    SmartLists.switchToTab = function (page, tabId) {
        var navContainer = page.querySelector('.localnav');
        var navButtons = navContainer ? navContainer.querySelectorAll('a[data-tab]') : [];
        var tabContents = page.querySelectorAll('[data-tab-content]');

        // Update navigation buttons
        navButtons.forEach(function (btn) {
            if (btn.getAttribute('data-tab') === tabId) {
                btn.classList.add('ui-btn-active');
            } else {
                btn.classList.remove('ui-btn-active');
            }
        });

        // Update tab content visibility
        tabContents.forEach(function (content) {
            var contentTabId = content.getAttribute('data-tab-content');
            if (contentTabId === tabId) {
                content.classList.remove('hide');
                // If this is the status tab, ensure status page loads after tab becomes visible
            } else {
                content.classList.add('hide');
            }
        });

        // Handle Status Page Polling (Centralized Logic)
        if (window.SmartLists && window.SmartLists.Status) {
            if (tabId === 'status') {
                // Use requestAnimationFrame to ensure DOM update is complete
                requestAnimationFrame(function () {
                    window.SmartLists.Status.initializeStatusPage();
                    window.SmartLists.Status.loadStatusPage();
                });
            } else {
                // Stop polling when leaving status tab
                window.SmartLists.Status.stopPolling();
                // Also stop aggressive polling if it's running
                if (window.SmartLists.Status.stopAggressivePolling) {
                    window.SmartLists.Status.stopAggressivePolling();
                }
            }
        }

        // Load playlist list when switching to manage tab
        if (tabId === 'manage') {
            // Load saved filter preferences first
            if (SmartLists.loadPlaylistFilterPreferences) {
                SmartLists.loadPlaylistFilterPreferences(page);
            }
            
            // Load playlist list with retry logic to handle script loading race conditions
            var loadListWithRetry = function(retryCount) {
                retryCount = retryCount || 0;
                const maxRetries = 10;
                if (SmartLists.loadPlaylistList) {
                    SmartLists.loadPlaylistList(page);
                } else if (retryCount < maxRetries) {
                    setTimeout(function() {
                        loadListWithRetry(retryCount + 1);
                    }, 100); // 100ms delay between retries
                } else {
                    console.error('SmartLists: Failed to load playlist list - loadPlaylistList function not available after retries');
                    // Show error message to user
                    var container = page.querySelector('#playlist-list-container');
                    if (container) {
                        container.innerHTML = '<p style="color: var(--jf-palette-error-main);">Failed to load playlist list. Please refresh the page.</p>';
                    }
                }
            };
            loadListWithRetry(0);
        }

        // Populate defaults when switching to create tab
        if (tabId === 'create') {
            // Check if form is empty (not in edit mode) and populate defaults
            const editState = SmartLists.getPageEditState(page);
            if (!editState.editMode) {
                // Only populate defaults if form fields are empty
                const playlistName = page.querySelector('#playlistName');
                if (playlistName && !playlistName.value) {
                    SmartLists.populateFormDefaults(page);
                }
            }
        }

        // Note: Status page loading is now handled in the tab visibility update above
        // to ensure it happens after the tab is visible

        // Update URL
        SmartLists.updateUrl(tabId);
    };

    SmartLists.setupNavigation = function (page) {
        var navContainer = page.querySelector('.localnav');
        if (!navContainer) {
            return;
        }

        // Prevent multiple setups on the same navigation
        if (navContainer._navInitialized) return;
        navContainer._navInitialized = true;

        // Apply Jellyfin's native styling to the navigation container
        SmartLists.applyStyles(navContainer, {
            marginBottom: '0.5em'
        });

        // Set initial active tab - use requestAnimationFrame to ensure DOM is ready
        var initialTab = SmartLists.getCurrentTab();
        requestAnimationFrame(function() {
            SmartLists.switchToTab(page, initialTab);
        });

        // Use shared tab switching helper
        function setActiveTab(tabId) {
            SmartLists.switchToTab(page, tabId);
        }

        // Create AbortController for navigation click listeners
        var navAbortController = SmartLists.createAbortController();
        var navSignal = navAbortController.signal;

        // Store controller for cleanup
        navContainer._navAbortController = navAbortController;

        // Handle navigation clicks
        var navButtons = navContainer.querySelectorAll('a[data-tab]');
        navButtons.forEach(function (button) {
            button.addEventListener('click', function (e) {
                e.preventDefault();
                var tabId = button.getAttribute('data-tab');

                // Hide any open modals when switching tabs
                var deleteModal = page.querySelector('#delete-confirm-modal');
                if (deleteModal && !deleteModal.classList.contains('hide')) {
                    deleteModal.classList.add('hide');
                    SmartLists.cleanupModalListeners(deleteModal);
                }
                var refreshModal = page.querySelector('#refresh-confirm-modal');
                if (refreshModal && !refreshModal.classList.contains('hide')) {
                    refreshModal.classList.add('hide');
                    SmartLists.cleanupModalListeners(refreshModal);
                }

                // Use shared tab switching helper (includes URL update)
                setActiveTab(tabId);

                // Initialize status page when status tab is clicked
                // Logic moved to switchToTab to handle all navigation methods (clicks, hashchange, etc.)
            }, SmartLists.getEventListenerOptions(navSignal));
        });

        // Handle browser back/forward navigation via hashchange
        // This ensures status page data loads when navigating via browser buttons
        window.addEventListener('hashchange', function () {
            // Get the current tab from the URL hash
            const currentTab = SmartLists.getCurrentTab();
            // Switch to that tab, which will trigger data loading for status page
            SmartLists.switchToTab(page, currentTab);
        }, SmartLists.getEventListenerOptions(navSignal));

        // Note: No popstate handler needed - hashchange handles browser navigation

        // Initial tab already set above to prevent flash
    };

    // ===== KEBAB MENU HELPERS =====
    SmartLists.closeAllKebabMenus = function (page) {
        var openMenus = page.querySelectorAll('.playlist-kebab-menu.open');
        openMenus.forEach(function (menu) {
            menu.classList.remove('open');
            menu.style.position = '';
            menu.style.top = '';
            menu.style.right = '';
            menu.style.left = '';
        });
    };

    // ===== EVENT LISTENERS SETUP =====
    SmartLists.setupEventListeners = function (page) {
        // Create AbortController for page event listeners
        const pageAbortController = SmartLists.createAbortController();
        const pageSignal = pageAbortController.signal;

        // Store controller on the page for cleanup
        page._pageAbortController = pageAbortController;

        // Setup playlist naming event listeners
        SmartLists.setupPlaylistNamingListeners(page, pageSignal);

        // Setup list type change handler
        const listTypeSelect = page.querySelector('#listType');
        if (listTypeSelect) {
            listTypeSelect.addEventListener('change', function () {
                SmartLists.handleListTypeChange(page);
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        // Match-by-members toggle changes which rule fields are offered for container-only lists
        const matchByMembersCheckbox = page.querySelector('#matchByMembers');
        if (matchByMembersCheckbox) {
            matchByMembersCheckbox.addEventListener('change', function () {
                SmartLists.applyMediaTypeDependentUpdates(page);
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        // Setup bumper section handlers
        const bumperMediaTypeSelect = page.querySelector('#bumperMediaType');
        if (bumperMediaTypeSelect) {
            // Populate from the canonical media-type constant, filtered to playlist-supported
            // types (bumpers are woven into playlists, so collection-only types are excluded)
            const bumperTypeOptions = [{ value: '', label: 'None (disabled)' }];
            SmartLists.mediaTypes.forEach(function (mediaType) {
                if (!mediaType.CollectionOnly) {
                    bumperTypeOptions.push({ value: mediaType.Value, label: mediaType.Label });
                }
            });
            SmartLists.populateSelectElement(bumperMediaTypeSelect, bumperTypeOptions);
            bumperMediaTypeSelect.addEventListener('change', function () {
                SmartLists.updateBumperSectionVisibility(page);
                // Create the first rule group on first enable; refilter fields on type change
                const container = page.querySelector('#bumper-rules-container');
                if (this.value && container && container.children.length === 0) {
                    SmartLists.createInitialLogicGroup(page, 'bumper');
                } else if (SmartLists.updateAllFieldSelects) {
                    SmartLists.updateAllFieldSelects(page);
                }
            }, SmartLists.getEventListenerOptions(pageSignal));
        }
        const addBumperGroupBtn = page.querySelector('#add-bumper-rule-group');
        if (addBumperGroupBtn) {
            addBumperGroupBtn.addEventListener('click', function () {
                SmartLists.addNewLogicGroup(page, 'bumper');
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        page.addEventListener('click', function (e) {
            const target = e.target;

            // Handle rule action buttons
            const andBtn = target.closest('.and-btn');
            if (andBtn) {
                const ruleRow = andBtn.closest('.rule-row');
                const logicGroup = ruleRow ? ruleRow.closest('.logic-group') : null;
                if (logicGroup && SmartLists.addRuleToGroup) {
                    SmartLists.addRuleToGroup(page, logicGroup);
                }
            }

            const orBtn = target.closest('.or-btn');
            if (orBtn) {
                if (SmartLists.addNewLogicGroup) {
                    // Add the new group to the same container (main or bumper) as the clicked rule
                    const orLogicGroup = orBtn.closest('.logic-group');
                    const orScope = (orLogicGroup && orLogicGroup.getAttribute('data-rule-scope')) || 'main';
                    SmartLists.addNewLogicGroup(page, orScope);
                }
            }

            const deleteBtn = target.closest('.delete-btn');
            if (deleteBtn) {
                const ruleRow = deleteBtn.closest('.rule-row');
                if (ruleRow && SmartLists.removeRule) {
                    SmartLists.removeRule(page, ruleRow);
                }
            }

            const cloneRuleBtn = target.closest('.clone-rule-btn');
            if (cloneRuleBtn) {
                const ruleRow = cloneRuleBtn.closest('.rule-row');
                if (ruleRow && SmartLists.cloneRule) {
                    SmartLists.cloneRule(page, ruleRow);
                }
            }

            const cloneGroupBtn = target.closest('.clone-group-btn');
            if (cloneGroupBtn) {
                const logicGroup = cloneGroupBtn.closest('.logic-group');
                if (logicGroup && SmartLists.cloneLogicGroup) {
                    SmartLists.cloneLogicGroup(page, logicGroup);
                }
            }

            const moveGroupUpBtn = target.closest('.move-group-up-btn');
            if (moveGroupUpBtn) {
                const logicGroup = moveGroupUpBtn.closest('.logic-group');
                if (logicGroup && SmartLists.moveLogicGroup) {
                    SmartLists.moveLogicGroup(page, logicGroup, 'up');
                }
            }

            const moveGroupDownBtn = target.closest('.move-group-down-btn');
            if (moveGroupDownBtn) {
                const logicGroup = moveGroupDownBtn.closest('.logic-group');
                if (logicGroup && SmartLists.moveLogicGroup) {
                    SmartLists.moveLogicGroup(page, logicGroup, 'down');
                }
            }

            const deleteGroupBtn = target.closest('.delete-group-btn');
            if (deleteGroupBtn) {
                const logicGroup = deleteGroupBtn.closest('.logic-group');
                if (logicGroup && SmartLists.removeLogicGroup) {
                    SmartLists.removeLogicGroup(page, logicGroup);
                }
            }

            // Handle other buttons
            if (target.closest('#clearFormBtn')) {
                if (SmartLists.clearForm) {
                    SmartLists.clearForm(page);
                }
            }
            if (target.closest('#saveSettingsBtn')) {
                SmartLists.saveConfiguration(page);
            }
            if (target.closest('#refreshPlaylistsBtn')) {
                if (SmartLists.showRefreshConfirmModal) {
                    SmartLists.showRefreshConfirmModal(page, SmartLists.refreshAllPlaylists);
                }
            }
            if (target.closest('#refreshPlaylistListBtn')) {
                if (SmartLists.loadPlaylistList) {
                    SmartLists.loadPlaylistList(page);
                }
            }
            if (target.closest('#createBackupBtn')) {
                if (SmartLists.createBackup) {
                    SmartLists.createBackup();
                }
            }
            if (target.closest('#restoreBtn')) {
                if (SmartLists.uploadAndRestore) {
                    SmartLists.uploadAndRestore(page);
                }
            }
            if (target.closest('#refreshBackupListBtn')) {
                if (SmartLists.loadBackupList) {
                    SmartLists.loadBackupList();
                }
            }
            if (target.closest('.backup-restore-btn')) {
                const restoreFilename = target.closest('.backup-restore-btn').getAttribute('data-filename');
                if (restoreFilename && SmartLists.showBackupRestoreConfirm) {
                    SmartLists.showBackupRestoreConfirm(restoreFilename);
                }
            }
            if (target.closest('.backup-download-btn')) {
                const downloadFilename = target.closest('.backup-download-btn').getAttribute('data-filename');
                if (downloadFilename && SmartLists.downloadBackup) {
                    SmartLists.downloadBackup(downloadFilename);
                }
            }
            if (target.closest('.backup-delete-btn')) {
                const deleteFilename = target.closest('.backup-delete-btn').getAttribute('data-filename');
                if (deleteFilename && SmartLists.showBackupDeleteConfirm) {
                    SmartLists.showBackupDeleteConfirm(deleteFilename);
                }
            }
            if (target.closest('#addImageBtn')) {
                if (SmartLists.addImageRow) {
                    SmartLists.addImageRow(page);
                }
            }
            if (target.closest('.remove-image-btn')) {
                var button = target.closest('.remove-image-btn');
                var rowId = button.getAttribute('data-row-id');
                if (rowId && SmartLists.removeImageRow) {
                    SmartLists.removeImageRow(page, rowId);
                }
            }
            if (target.closest('.delete-playlist-btn')) {
                const button = target.closest('.delete-playlist-btn');
                if (SmartLists.showDeleteConfirm) {
                    SmartLists.showDeleteConfirm(page, button.getAttribute('data-playlist-id'), button.getAttribute('data-playlist-name'));
                }
            }
            if (target.closest('.edit-playlist-btn')) {
                const button = target.closest('.edit-playlist-btn');
                if (SmartLists.editPlaylist) {
                    SmartLists.editPlaylist(page, button.getAttribute('data-playlist-id'));
                }
            }
            if (target.closest('.clone-playlist-btn')) {
                const button = target.closest('.clone-playlist-btn');
                if (SmartLists.clonePlaylist) {
                    SmartLists.clonePlaylist(page, button.getAttribute('data-playlist-id'), button.getAttribute('data-playlist-name'));
                }
            }
            if (target.closest('#useTemplateBtn')) {
                const templateSelect = page.querySelector('#templateSelect');
                if (templateSelect && templateSelect.value && SmartLists.useTemplate) {
                    SmartLists.useTemplate(page, templateSelect.value);
                }
            }
            if (target.closest('.refresh-playlist-btn')) {
                const button = target.closest('.refresh-playlist-btn');
                if (SmartLists.refreshPlaylist) {
                    SmartLists.refreshPlaylist(button.getAttribute('data-playlist-id'), button.getAttribute('data-playlist-name'));
                }
            }
            if (target.closest('.missing-items-btn')) {
                const button = target.closest('.missing-items-btn');
                if (SmartLists.showMissingItems) {
                    SmartLists.showMissingItems(page, button.getAttribute('data-playlist-id'), button.getAttribute('data-playlist-name'));
                }
            }
            if (target.closest('.enable-playlist-btn')) {
                const button = target.closest('.enable-playlist-btn');
                if (SmartLists.enablePlaylist) {
                    SmartLists.enablePlaylist(page, button.getAttribute('data-playlist-id'), button.getAttribute('data-playlist-name'));
                }
            }
            if (target.closest('.disable-playlist-btn')) {
                const button = target.closest('.disable-playlist-btn');
                if (SmartLists.disablePlaylist) {
                    SmartLists.disablePlaylist(page, button.getAttribute('data-playlist-id'), button.getAttribute('data-playlist-name'));
                }
            }
            if (target.closest('.convert-playlist-btn')) {
                const button = target.closest('.convert-playlist-btn');
                if (SmartLists.convertPlaylist) {
                    SmartLists.convertPlaylist(page, button.getAttribute('data-playlist-id'), button.getAttribute('data-playlist-name'), button.getAttribute('data-target-type'));
                }
            }
            if (target.closest('#cancelEditBtn')) {
                if (SmartLists.cancelEdit) {
                    SmartLists.cancelEdit(page);
                }
            }
            if (target.closest('#expandAllBtn')) {
                if (SmartLists.toggleAllPlaylists) {
                    SmartLists.toggleAllPlaylists(page);
                }
            }

            // Kebab menu in collapsed header
            if (target.closest('.kebab-btn')) {
                e.stopPropagation();
                var kebabBtn = target.closest('.kebab-btn');
                var kebabContainer = kebabBtn.closest('.playlist-kebab-container');
                var kebabMenu = kebabContainer ? kebabContainer.querySelector('.playlist-kebab-menu') : null;
                if (kebabMenu) {
                    // Close all other open kebab menus first
                    var allMenus = page.querySelectorAll('.playlist-kebab-menu.open');
                    allMenus.forEach(function (menu) {
                        if (menu !== kebabMenu) {
                            menu.classList.remove('open');
                            menu.style.position = '';
                            menu.style.top = '';
                            menu.style.right = '';
                            menu.style.left = '';
                        }
                    });
                    // Toggle this menu
                    var isOpen = kebabMenu.classList.toggle('open');
                    if (isOpen) {
                        // Position the menu using fixed positioning to avoid clipping
                        var btnRect = kebabBtn.getBoundingClientRect();
                        kebabMenu.style.position = 'fixed';
                        // Open upward when the menu would run past the bottom of the viewport and fits above
                        var menuHeight = kebabMenu.offsetHeight;
                        var below = btnRect.bottom + 4;
                        var above = btnRect.top - 8 - menuHeight; // 4px gap + the menu's 0.25em margin-top
                        kebabMenu.style.top = (below + menuHeight > window.innerHeight && above >= 0 ? above : below) + 'px';
                        kebabMenu.style.right = (window.innerWidth - btnRect.right) + 'px';
                        kebabMenu.style.left = 'auto';
                    } else {
                        kebabMenu.style.position = '';
                        kebabMenu.style.top = '';
                        kebabMenu.style.right = '';
                        kebabMenu.style.left = '';
                    }
                }
                return;
            }
            if (target.closest('.kebab-edit-btn')) {
                e.stopPropagation();
                var editBtn = target.closest('.kebab-edit-btn');
                SmartLists.closeAllKebabMenus(page);
                if (SmartLists.editPlaylist) {
                    SmartLists.editPlaylist(page, editBtn.getAttribute('data-playlist-id'));
                }
                return;
            }
            if (target.closest('.kebab-clone-btn')) {
                e.stopPropagation();
                var cloneBtn = target.closest('.kebab-clone-btn');
                SmartLists.closeAllKebabMenus(page);
                if (SmartLists.clonePlaylist) {
                    SmartLists.clonePlaylist(page, cloneBtn.getAttribute('data-playlist-id'), cloneBtn.getAttribute('data-playlist-name'));
                }
                return;
            }
            if (target.closest('.kebab-refresh-btn')) {
                e.stopPropagation();
                var refreshBtn = target.closest('.kebab-refresh-btn');
                SmartLists.closeAllKebabMenus(page);
                if (!refreshBtn.classList.contains('disabled') && SmartLists.refreshPlaylist) {
                    SmartLists.refreshPlaylist(refreshBtn.getAttribute('data-playlist-id'), refreshBtn.getAttribute('data-playlist-name'));
                }
                return;
            }
            if (target.closest('.kebab-missing-items-btn')) {
                e.stopPropagation();
                var missingItemsBtn = target.closest('.kebab-missing-items-btn');
                SmartLists.closeAllKebabMenus(page);
                if (SmartLists.showMissingItems) {
                    SmartLists.showMissingItems(page, missingItemsBtn.getAttribute('data-playlist-id'), missingItemsBtn.getAttribute('data-playlist-name'));
                }
                return;
            }
            if (target.closest('.kebab-enable-btn')) {
                e.stopPropagation();
                var enableBtn = target.closest('.kebab-enable-btn');
                SmartLists.closeAllKebabMenus(page);
                if (SmartLists.enablePlaylist) {
                    SmartLists.enablePlaylist(page, enableBtn.getAttribute('data-playlist-id'), enableBtn.getAttribute('data-playlist-name'));
                }
                return;
            }
            if (target.closest('.kebab-disable-btn')) {
                e.stopPropagation();
                var disableBtn = target.closest('.kebab-disable-btn');
                SmartLists.closeAllKebabMenus(page);
                if (SmartLists.disablePlaylist) {
                    SmartLists.disablePlaylist(page, disableBtn.getAttribute('data-playlist-id'), disableBtn.getAttribute('data-playlist-name'));
                }
                return;
            }
            if (target.closest('.kebab-convert-btn')) {
                e.stopPropagation();
                var convertBtn = target.closest('.kebab-convert-btn');
                SmartLists.closeAllKebabMenus(page);
                if (SmartLists.convertPlaylist) {
                    SmartLists.convertPlaylist(page, convertBtn.getAttribute('data-playlist-id'), convertBtn.getAttribute('data-playlist-name'), convertBtn.getAttribute('data-target-type'));
                }
                return;
            }
            if (target.closest('.kebab-delete-btn')) {
                e.stopPropagation();
                var kebabDelBtn = target.closest('.kebab-delete-btn');
                SmartLists.closeAllKebabMenus(page);
                if (SmartLists.showDeleteConfirm) {
                    SmartLists.showDeleteConfirm(page, kebabDelBtn.getAttribute('data-playlist-id'), kebabDelBtn.getAttribute('data-playlist-name'));
                }
                return;
            }

            // Close kebab menus when clicking outside
            if (!target.closest('.playlist-kebab-container')) {
                SmartLists.closeAllKebabMenus(page);
            }

            if (target.closest('#advanced-options-header')) {
                if (SmartLists.toggleAdvancedOptions) {
                    SmartLists.toggleAdvancedOptions(page);
                }
                return;
            }

            if (target.closest('.playlist-header')) {
                const playlistCard = target.closest('.playlist-card');
                if (playlistCard && SmartLists.togglePlaylistCard) {
                    SmartLists.togglePlaylistCard(playlistCard);
                }
            }

            // Bulk operations
            if (target.closest('#selectAllCheckbox')) {
                if (SmartLists.toggleSelectAll) {
                    SmartLists.toggleSelectAll(page);
                }
            }
            if (target.closest('#bulkApplyBtn')) {
                if (SmartLists.handleBulkApply) {
                    SmartLists.handleBulkApply(page);
                }
            }
            if (target.classList.contains('playlist-checkbox')) {
                e.stopPropagation(); // Prevent triggering playlist header click
                if (SmartLists.updateSelectedCount) {
                    SmartLists.updateSelectedCount(page);
                }
            }
            if (target.closest('.emby-checkbox-label') && target.closest('.playlist-header')) {
                const label = target.closest('.emby-checkbox-label');
                const checkbox = label.querySelector('.playlist-checkbox');
                if (checkbox && target !== checkbox) {
                    e.stopPropagation(); // Prevent triggering playlist header click
                    // Let the label's default behavior handle the checkbox toggle
                }
            }
        }, SmartLists.getEventListenerOptions(pageSignal));

        const playlistForm = page.querySelector('#playlistForm');
        if (playlistForm) {
            playlistForm.addEventListener('submit', function (e) {
                e.preventDefault();
                if (SmartLists.createPlaylist) {
                    SmartLists.createPlaylist(page);
                }
            }, SmartLists.getEventListenerOptions(pageSignal));

            // If native validation flags a control hidden inside the collapsed
            // Advanced fold, expand the fold so the browser can focus it.
            // ('invalid' doesn't bubble — use capture.)
            playlistForm.addEventListener('invalid', function (e) {
                const body = page.querySelector('#advanced-options-body');
                if (body && body.style.display === 'none' && body.contains(e.target)) {
                    SmartLists.toggleAdvancedOptions(page, true);
                }
            }, { capture: true, signal: pageSignal });
        }

        const randomGroupSelectionEnabled = page.querySelector('#randomGroupSelectionEnabled');
        if (randomGroupSelectionEnabled) {
            randomGroupSelectionEnabled.addEventListener('change', function () {
                if (SmartLists.syncRandomGroupSelectionUI) {
                    SmartLists.syncRandomGroupSelectionUI(page);
                }
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        // Add search input event listener
        const searchInput = page.querySelector('#playlistSearchInput');
        const clearSearchBtn = page.querySelector('#clearSearchBtn');
        if (searchInput) {
            // Store search timeout on the page for cleanup
            page._searchTimeout = null;

            // Function to update clear button visibility
            const updateClearButtonVisibility = function () {
                if (clearSearchBtn) {
                    clearSearchBtn.style.display = searchInput.value.trim() ? 'flex' : 'none';
                }
            };

            // Use debounced search to avoid too many re-renders
            searchInput.addEventListener('input', function () {
                updateClearButtonVisibility();
                clearTimeout(page._searchTimeout);
                page._searchTimeout = setTimeout(async function () {
                    try {
                        if (SmartLists.applySearchFilter) {
                            await SmartLists.applySearchFilter(page);
                        }
                    } catch (err) {
                        console.error('Error during search:', err);
                        SmartLists.showNotification('Search error: ' + err.message);
                    }
                }, 300); // 300ms delay
            }, SmartLists.getEventListenerOptions(pageSignal));

            // Also search on Enter key
            searchInput.addEventListener('keydown', function (e) {
                if (e.key === 'Enter') {
                    clearTimeout(page._searchTimeout);
                    if (SmartLists.applySearchFilter) {
                        SmartLists.applySearchFilter(page).catch(function (err) {
                            console.error('Error during search:', err);
                            SmartLists.showNotification('Search error: ' + err.message);
                        });
                    }
                }
            }, SmartLists.getEventListenerOptions(pageSignal));

            // Handle clear button click
            if (clearSearchBtn) {
                clearSearchBtn.addEventListener('click', function () {
                    searchInput.value = '';
                    updateClearButtonVisibility();
                    clearTimeout(page._searchTimeout);
                    if (SmartLists.applySearchFilter) {
                        SmartLists.applySearchFilter(page).catch(function (err) {
                            console.error('Error during search:', err);
                            SmartLists.showNotification('Search error: ' + err.message);
                        });
                    }
                    searchInput.focus(); // Return focus to search input
                }, SmartLists.getEventListenerOptions(pageSignal));
            }

            // Initialize clear button visibility
            updateClearButtonVisibility();
        }

        // Generic event listener setup - eliminates DRY violations
        if (SmartLists.setupFilterEventListeners) {
            SmartLists.setupFilterEventListeners(page, pageSignal);
        }

        const clearFiltersBtn = page.querySelector('#clearFiltersBtn');
        if (clearFiltersBtn) {
            clearFiltersBtn.addEventListener('click', function () {
                if (SmartLists.clearAllFilters) {
                    SmartLists.clearAllFilters(page);
                }
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        // Add restore drop zone event listeners
        const restoreFileInput = page.querySelector('#restoreFile');
        const restoreDropZone = page.querySelector('#restoreDropZone');
        const restoreDropZoneContent = page.querySelector('#restoreDropZoneContent');
        const restoreFileSelected = page.querySelector('#restoreFileSelected');
        const restoreSelectedFileName = page.querySelector('#restoreSelectedFileName');
        const restoreSelectedListCount = page.querySelector('#restoreSelectedListCount');
        const restoreCancelBtn = page.querySelector('#restoreCancelBtn');

        // Get CSS variable values for dynamic styling
        var themeColors = SmartLists.getThemeColors();
        var successColor = themeColors.successColor;
        var primaryColor = themeColors.primaryColor;
        var dividerColor = themeColors.dividerColor;
        var successBg = themeColors.successBg;
        var primaryBg = themeColors.primaryBg;

        function showRestoreFileSelectedState(fileName, listCount) {
            if (restoreDropZoneContent) restoreDropZoneContent.style.display = 'none';
            if (restoreFileSelected) restoreFileSelected.style.display = 'block';
            if (restoreSelectedFileName) restoreSelectedFileName.textContent = fileName;
            if (restoreSelectedListCount) {
                if (listCount !== undefined && listCount >= 0) {
                    restoreSelectedListCount.textContent = listCount + ' list' + (listCount !== 1 ? 's' : '') + ' in backup';
                } else if (listCount === -1) {
                    restoreSelectedListCount.textContent = 'Unable to read backup contents';
                } else {
                    restoreSelectedListCount.textContent = 'Analyzing...';
                }
            }
            if (restoreDropZone) {
                restoreDropZone.style.borderColor = successColor;
                restoreDropZone.style.borderStyle = 'solid';
                restoreDropZone.style.background = successBg;
            }
        }

        function resetRestoreDropZone() {
            if (restoreFileInput) restoreFileInput.value = '';
            if (restoreDropZoneContent) restoreDropZoneContent.style.display = 'block';
            if (restoreFileSelected) restoreFileSelected.style.display = 'none';
            if (restoreSelectedFileName) restoreSelectedFileName.textContent = '';
            if (restoreSelectedListCount) restoreSelectedListCount.textContent = '';
            if (restoreDropZone) {
                restoreDropZone.style.borderColor = dividerColor;
                restoreDropZone.style.borderStyle = 'dashed';
                restoreDropZone.style.background = 'transparent';
            }
        }

        if (restoreFileInput) {
            restoreFileInput.addEventListener('change', function () {
                if (this.files && this.files.length > 0) {
                    var file = this.files[0];
                    showRestoreFileSelectedState(file.name);
                    // Preview the file to get list count
                    if (SmartLists.previewBackupFile) {
                        SmartLists.previewBackupFile(file)
                            .then(function (preview) {
                                if (restoreSelectedListCount) {
                                    var count = preview.listCount;
                                    if (count >= 0) {
                                        restoreSelectedListCount.textContent = count + ' list' + (count !== 1 ? 's' : '') + ' in backup';
                                    } else {
                                        restoreSelectedListCount.textContent = 'Unable to read backup contents';
                                    }
                                }
                            })
                            .catch(function () {
                                if (restoreSelectedListCount) {
                                    restoreSelectedListCount.textContent = '';
                                }
                            });
                    }
                } else {
                    resetRestoreDropZone();
                }
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        if (restoreDropZone) {
            // Click to browse
            restoreDropZone.addEventListener('click', function (e) {
                // Don't trigger file browser if clicking on buttons
                if (e.target.closest('button')) return;
                if (restoreFileInput) restoreFileInput.click();
            }, SmartLists.getEventListenerOptions(pageSignal));

            // Drag and drop handling
            restoreDropZone.addEventListener('dragover', function (e) {
                e.preventDefault();
                e.stopPropagation();
                this.style.borderColor = primaryColor;
                this.style.borderStyle = 'solid';
                this.style.background = primaryBg;
            }, SmartLists.getEventListenerOptions(pageSignal));

            restoreDropZone.addEventListener('dragleave', function (e) {
                e.preventDefault();
                e.stopPropagation();
                // Restore appropriate state
                if (restoreFileInput && restoreFileInput.files && restoreFileInput.files.length > 0) {
                    this.style.borderColor = successColor;
                    this.style.borderStyle = 'solid';
                    this.style.background = successBg;
                } else {
                    this.style.borderColor = dividerColor;
                    this.style.borderStyle = 'dashed';
                    this.style.background = 'transparent';
                }
            }, SmartLists.getEventListenerOptions(pageSignal));

            restoreDropZone.addEventListener('drop', function (e) {
                e.preventDefault();
                e.stopPropagation();
                var files = e.dataTransfer.files;
                if (files && files.length > 0) {
                    var file = files[0];
                    if (file.name.toLowerCase().endsWith('.zip')) {
                        // Create a new DataTransfer to set files on input
                        var dataTransfer = new DataTransfer();
                        dataTransfer.items.add(file);
                        restoreFileInput.files = dataTransfer.files;
                        showRestoreFileSelectedState(file.name);
                        // Preview the file to get list count
                        if (SmartLists.previewBackupFile) {
                            SmartLists.previewBackupFile(file)
                                .then(function (preview) {
                                    if (restoreSelectedListCount) {
                                        var count = preview.listCount;
                                        if (count >= 0) {
                                            restoreSelectedListCount.textContent = count + ' list' + (count !== 1 ? 's' : '') + ' in backup';
                                        } else {
                                            restoreSelectedListCount.textContent = 'Unable to read backup contents';
                                        }
                                    }
                                })
                                .catch(function () {
                                    if (restoreSelectedListCount) {
                                        restoreSelectedListCount.textContent = '';
                                    }
                                });
                        }
                    } else {
                        SmartLists.showNotification('Please select a ZIP file', 'warning');
                        resetRestoreDropZone();
                    }
                }
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        if (restoreCancelBtn) {
            restoreCancelBtn.addEventListener('click', function (e) {
                e.stopPropagation();
                resetRestoreDropZone();
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        // Expose resetRestoreDropZone for use after successful restore
        SmartLists.resetRestoreDropZone = resetRestoreDropZone;

        // Initialize backup list and delete modal (admin pages only)
        if (!SmartLists.IS_USER_PAGE && page.querySelector('#backupListTable')) {
            SmartLists.initializeBackupFeatures(page, pageSignal);
        }
    };

    // ===== BACKUP FEATURES =====

    /**
     * Initialize backup list and delete modal handlers
     */
    SmartLists.initializeBackupFeatures = function (page, pageSignal) {
        // Load backup list on page load
        SmartLists.loadBackupList();

        // Setup backup delete modal handlers
        var backupDeleteModal = page.querySelector('#backup-delete-modal');
        var backupDeleteCancelBtn = page.querySelector('#backup-delete-cancel-btn');
        var backupDeleteConfirmBtn = page.querySelector('#backup-delete-confirm-btn');

        if (backupDeleteCancelBtn) {
            backupDeleteCancelBtn.addEventListener('click', function () {
                SmartLists.hideBackupDeleteModal();
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        if (backupDeleteConfirmBtn) {
            backupDeleteConfirmBtn.addEventListener('click', function () {
                var filename = backupDeleteConfirmBtn.getAttribute('data-filename');
                if (filename && SmartLists.deleteBackup) {
                    SmartLists.deleteBackup(filename);
                }
                SmartLists.hideBackupDeleteModal();
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        // Click on backdrop to close modal
        if (backupDeleteModal) {
            backupDeleteModal.addEventListener('click', function (e) {
                if (e.target === backupDeleteModal) {
                    SmartLists.hideBackupDeleteModal();
                }
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        // Setup backup restore modal handlers
        var backupRestoreModal = page.querySelector('#backup-restore-modal');
        var backupRestoreCancelBtn = page.querySelector('#backup-restore-cancel-btn');
        var backupRestoreConfirmBtn = page.querySelector('#backup-restore-confirm-btn');

        if (backupRestoreCancelBtn) {
            backupRestoreCancelBtn.addEventListener('click', function () {
                SmartLists.hideBackupRestoreModal();
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        if (backupRestoreConfirmBtn) {
            backupRestoreConfirmBtn.addEventListener('click', function () {
                var filename = backupRestoreConfirmBtn.getAttribute('data-filename');
                var overwriteCheckbox = page.querySelector('#backup-restore-overwrite-checkbox');
                var overwrite = overwriteCheckbox && overwriteCheckbox.checked;
                if (filename && SmartLists.restoreFromBackup) {
                    SmartLists.restoreFromBackup(filename, page, overwrite);
                }
                SmartLists.hideBackupRestoreModal();
            }, SmartLists.getEventListenerOptions(pageSignal));
        }

        // Click on backdrop to close restore modal
        if (backupRestoreModal) {
            backupRestoreModal.addEventListener('click', function (e) {
                if (e.target === backupRestoreModal) {
                    SmartLists.hideBackupRestoreModal();
                }
            }, SmartLists.getEventListenerOptions(pageSignal));
        }
    };

    /**
     * Load and render backup list
     */
    SmartLists.loadBackupList = function () {
        var loadingEl = document.querySelector('#backupListLoading');
        var emptyEl = document.querySelector('#backupListEmpty');
        var tableEl = document.querySelector('#backupListTable');
        var bodyEl = document.querySelector('#backupListBody');

        // Show loading state
        if (loadingEl) loadingEl.style.display = 'block';
        if (emptyEl) emptyEl.style.display = 'none';
        if (tableEl) tableEl.style.display = 'none';

        SmartLists.getBackups()
            .then(function (response) {
                var backups = response.backups || [];

                if (loadingEl) loadingEl.style.display = 'none';

                if (backups.length === 0) {
                    if (emptyEl) emptyEl.style.display = 'block';
                    if (tableEl) tableEl.style.display = 'none';
                } else {
                    if (emptyEl) emptyEl.style.display = 'none';
                    if (tableEl) tableEl.style.display = 'block';
                    SmartLists.renderBackupTable(backups, bodyEl);
                }
            })
            .catch(function (error) {
                console.error('Error loading backup list:', error);
                if (loadingEl) loadingEl.style.display = 'none';
                if (emptyEl) {
                    emptyEl.style.display = 'block';
                    emptyEl.innerHTML = '<span class="material-icons" style="font-size: 2em; display: block; margin-bottom: 0.5em;">error_outline</span><div>Failed to load backups. Please try again.</div>';
                }
            });
    };

    /**
     * Render backup table rows
     */
    SmartLists.renderBackupTable = function (backups, bodyEl) {
        if (!bodyEl) return;

        var html = '';
        for (var i = 0; i < backups.length; i++) {
            var backup = backups[i];
            var date = new Date(backup.createdAt);
            var formattedDatePart = date.toLocaleDateString();
            var formattedTimePart = date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
            var formattedSize = SmartLists.formatFileSize(backup.sizeBytes);
            var escapedFilename = SmartLists.escapeHtmlAttribute(backup.filename);

            var listCountDisplay = backup.listCount >= 0 ? String(backup.listCount) : '-';

            html += '<tr style="border-bottom: 1px solid var(--jf-palette-divider);">';
            html += '<td style="padding: 0.5em 0.75em; font-family: monospace; font-size: 0.85em; word-break: break-all;">' + SmartLists.escapeHtml(backup.filename) + '</td>';
            html += '<td style="padding: 0.5em 0.75em;"><span style="white-space: nowrap;">' + SmartLists.escapeHtml(formattedDatePart) + '</span> <span style="white-space: nowrap; opacity: 0.7;">' + SmartLists.escapeHtml(formattedTimePart) + '</span></td>';
            html += '<td style="padding: 0.5em 0.5em; text-align: center; white-space: nowrap;">' + SmartLists.escapeHtml(listCountDisplay) + '</td>';
            html += '<td style="padding: 0.5em 0.5em; text-align: right; white-space: nowrap;">' + SmartLists.escapeHtml(formattedSize) + '</td>';
            html += '<td style="padding: 0.5em 0.75em; text-align: center; white-space: nowrap;">';
            html += '<button is="emby-button" type="button" class="backup-restore-btn emby-button raised" data-filename="' + escapedFilename + '" title="Restore" style="padding: 0.3em 0.6em; margin: 0 0.2em; min-width: auto;">';
            html += '<span class="material-icons" style="font-size: 1.1em; vertical-align: middle;">restore</span>';
            html += '</button>';
            html += '<button is="emby-button" type="button" class="backup-download-btn emby-button raised" data-filename="' + escapedFilename + '" title="Download" style="padding: 0.3em 0.6em; margin: 0 0.2em; min-width: auto;">';
            html += '<span class="material-icons" style="font-size: 1.1em; vertical-align: middle;">download</span>';
            html += '</button>';
            html += '<button is="emby-button" type="button" class="backup-delete-btn emby-button raised danger" data-filename="' + escapedFilename + '" title="Delete" style="padding: 0.3em 0.6em; margin: 0 0.2em; min-width: auto;">';
            html += '<span class="material-icons" style="font-size: 1.1em; vertical-align: middle;">close</span>';
            html += '</button>';
            html += '</td>';
            html += '</tr>';
        }

        bodyEl.innerHTML = html;
    };

    /**
     * Format file size in human readable format
     */
    SmartLists.formatFileSize = function (bytes) {
        if (bytes === 0) return '0 B';
        var k = 1024;
        var sizes = ['B', 'KB', 'MB', 'GB', 'TB', 'PB'];
        var i = Math.min(Math.floor(Math.log(bytes) / Math.log(k)), sizes.length - 1);
        return parseFloat((bytes / Math.pow(k, i)).toFixed(1)) + ' ' + sizes[i];
    };

    /**
     * Show backup delete confirmation modal
     */
    SmartLists.showBackupDeleteConfirm = function (filename) {
        var modal = document.querySelector('#backup-delete-modal');
        var filenameEl = document.querySelector('#backup-delete-filename');
        var confirmBtn = document.querySelector('#backup-delete-confirm-btn');

        if (filenameEl) {
            filenameEl.textContent = filename;
        }
        if (confirmBtn) {
            confirmBtn.setAttribute('data-filename', filename);
        }
        if (modal) {
            // Apply modal styles using centralized configuration
            var modalContainer = modal.querySelector('.custom-modal-container');
            if (modalContainer && SmartLists.applyStyles && SmartLists.STYLES && SmartLists.STYLES.modal) {
                SmartLists.applyStyles(modalContainer, SmartLists.STYLES.modal.container);
                SmartLists.applyStyles(modal, SmartLists.STYLES.modal.backdrop);
            }
            modal.classList.remove('hide');
        }
    };

    /**
     * Hide backup delete confirmation modal
     */
    SmartLists.hideBackupDeleteModal = function () {
        var modal = document.querySelector('#backup-delete-modal');
        if (modal) {
            modal.classList.add('hide');
        }
    };

    /**
     * Show backup restore confirmation modal
     */
    SmartLists.showBackupRestoreConfirm = function (filename) {
        var modal = document.querySelector('#backup-restore-modal');
        var filenameEl = document.querySelector('#backup-restore-filename');
        var confirmBtn = document.querySelector('#backup-restore-confirm-btn');
        var overwriteCheckbox = document.querySelector('#backup-restore-overwrite-checkbox');

        if (filenameEl) {
            filenameEl.textContent = filename;
        }
        if (confirmBtn) {
            confirmBtn.setAttribute('data-filename', filename);
        }
        // Reset overwrite checkbox to unchecked by default
        if (overwriteCheckbox) {
            overwriteCheckbox.checked = false;
        }
        if (modal) {
            // Apply modal styles using centralized configuration
            var modalContainer = modal.querySelector('.custom-modal-container');
            if (modalContainer && SmartLists.applyStyles && SmartLists.STYLES && SmartLists.STYLES.modal) {
                SmartLists.applyStyles(modalContainer, SmartLists.STYLES.modal.container);
                SmartLists.applyStyles(modal, SmartLists.STYLES.modal.backdrop);
            }
            modal.classList.remove('hide');
        }
    };

    /**
     * Hide backup restore confirmation modal
     */
    SmartLists.hideBackupRestoreModal = function () {
        var modal = document.querySelector('#backup-restore-modal');
        if (modal) {
            modal.classList.add('hide');
        }
    };

    // ===== PLAYLIST NAMING =====
    SmartLists.updatePlaylistNamePreview = function (page) {
        const prefixElement = page.querySelector('#playlistNamePrefix');
        const suffixElement = page.querySelector('#playlistNameSuffix');
        const previewText = page.querySelector('#previewText');

        // Return early if preview text element is missing
        if (!previewText) {
            return;
        }

        // Use safe defaults: empty string for prefix, "[Smart]" for suffix
        const prefix = prefixElement ? prefixElement.value : '';
        const suffix = suffixElement ? suffixElement.value : '[Smart]';

        const exampleName = 'My Awesome List';
        let finalName = '';

        if (prefix) {
            finalName += prefix + ' ';
        }
        finalName += exampleName;
        if (suffix) {
            finalName += ' ' + suffix;
        }

        previewText.textContent = finalName;
    };

    SmartLists.setupPlaylistNamingListeners = function (page, signal) {
        const prefixInput = page.querySelector('#playlistNamePrefix');
        const suffixInput = page.querySelector('#playlistNameSuffix');

        if (prefixInput) {
            prefixInput.addEventListener('input', function () {
                SmartLists.updatePlaylistNamePreview(page);
            }, SmartLists.getEventListenerOptions(signal));
        }

        if (suffixInput) {
            suffixInput.addEventListener('input', function () {
                SmartLists.updatePlaylistNamePreview(page);
            }, SmartLists.getEventListenerOptions(signal));
        }
    };

    // ===== CONFIGURATION MANAGEMENT =====
    SmartLists.updateUserAgentContainers = function (page) {
        var userAgentModeEl = page.querySelector('#userAgentMode');
        var customContainer = page.querySelector('#customUserAgentContainer');
        var clonedContainer = page.querySelector('#clonedUserAgentContainer');
        var mode = userAgentModeEl ? userAgentModeEl.value : 'Default';
        if (customContainer) customContainer.style.display = mode === 'Custom' ? '' : 'none';
        if (clonedContainer) clonedContainer.style.display = (mode === 'Clone' || mode === 'AutoClone') ? '' : 'none';
    };

    SmartLists.loadConfiguration = function (page) {
        Dashboard.showLoadingMsg();
        SmartLists.getApiClient().getPluginConfiguration(SmartLists.getPluginId()).then(function (config) {
            const defaultSortByEl = page.querySelector('#defaultSortBy');
            const defaultSortOrderEl = page.querySelector('#defaultSortOrder');
            const defaultIgnoreArticlesCheckbox = page.querySelector('#defaultIgnoreArticles');
            const defaultIgnoreArticlesContainer = page.querySelector('#defaultIgnoreArticlesContainer');
            const defaultListTypeEl = page.querySelector('#defaultListType');
            const defaultMakePublicEl = page.querySelector('#defaultMakePublic');
            const defaultMinItemsEl = page.querySelector('#defaultMinItems');
            const defaultMaxItemsEl = page.querySelector('#defaultMaxItems');
            const defaultMaxPlayTimeMinutesEl = page.querySelector('#defaultMaxPlayTimeMinutes');
            const defaultAutoRefreshEl = page.querySelector('#defaultAutoRefresh');
            const playlistNamePrefixEl = page.querySelector('#playlistNamePrefix');
            const playlistNameSuffixEl = page.querySelector('#playlistNameSuffix');

            // Handle backwards compatibility for DefaultSortBy with "(Ignore Articles)"
            let sortBy = config.DefaultSortBy || 'NoOrder';
            let ignoreArticles = false;

            if (sortBy === 'Name (Ignore Articles)') {
                sortBy = 'Name';
                ignoreArticles = true;
            } else if (sortBy === 'SeriesName (Ignore Articles)') {
                sortBy = 'SeriesName';
                ignoreArticles = true;
            }

            if (defaultSortByEl) defaultSortByEl.value = sortBy;
            if (defaultSortOrderEl) defaultSortOrderEl.value = config.DefaultSortOrder || 'Ascending';
            if (defaultIgnoreArticlesCheckbox) defaultIgnoreArticlesCheckbox.checked = ignoreArticles;

            // Show/hide ignore articles checkbox based on current sort selection
            if (defaultIgnoreArticlesContainer) {
                const showCheckbox = (sortBy === 'Name' || sortBy === 'SeriesName');
                defaultIgnoreArticlesContainer.style.display = showCheckbox ? '' : 'none';
            }

            if (defaultListTypeEl) defaultListTypeEl.value = config.DefaultListType || 'Playlist';

            // Options are populated synchronously in populateStaticSelects before this async load resolves
            if (SmartLists.setSelectedItems) {
                SmartLists.setSelectedItems(page, 'defaultMediaTypesMultiSelect', config.DefaultMediaTypes || [], 'default-media-types-checkbox', 'None (default)');
            }

            if (defaultMakePublicEl) defaultMakePublicEl.checked = config.DefaultMakePublic || false;

            if (defaultMinItemsEl) defaultMinItemsEl.value = SmartLists.getDefaultMinItems(config);

            // Smart list badge defaults to enabled, so only an explicit false unchecks it
            const showSmartListBadgeEl = page.querySelector('#showSmartListBadge');
            if (showSmartListBadgeEl) showSmartListBadgeEl.checked = config.ShowSmartListBadge !== false;
            if (defaultMaxItemsEl) defaultMaxItemsEl.value = config.DefaultMaxItems !== undefined && config.DefaultMaxItems !== null ? config.DefaultMaxItems : 500;
            if (defaultMaxPlayTimeMinutesEl) defaultMaxPlayTimeMinutesEl.value = config.DefaultMaxPlayTimeMinutes !== undefined && config.DefaultMaxPlayTimeMinutes !== null ? config.DefaultMaxPlayTimeMinutes : 0;

            if (defaultAutoRefreshEl) defaultAutoRefreshEl.value = config.DefaultAutoRefresh || 'OnLibraryChanges';

            if (playlistNamePrefixEl) playlistNamePrefixEl.value = config.PlaylistNamePrefix !== undefined && config.PlaylistNamePrefix !== null ? config.PlaylistNamePrefix : '';
            if (playlistNameSuffixEl) playlistNameSuffixEl.value = config.PlaylistNameSuffix !== undefined && config.PlaylistNameSuffix !== null ? config.PlaylistNameSuffix : '[Smart]';

            // Load processing batch size setting
            const processingBatchSizeEl = page.querySelector('#processingBatchSize');
            if (processingBatchSizeEl) {
                processingBatchSizeEl.value = config.ProcessingBatchSize !== undefined && config.ProcessingBatchSize !== null && config.ProcessingBatchSize > 0 ? config.ProcessingBatchSize : 300;
            }

            // Load enable user page setting
            const enableUserPageEl = page.querySelector('#enableUserPage');
            if (enableUserPageEl) {
                enableUserPageEl.checked = config.EnableUserPage !== undefined && config.EnableUserPage !== null ? config.EnableUserPage : true;
            }

            // Load allowed users for user page access
            if (config.AllowedUserPageUsers && Array.isArray(config.AllowedUserPageUsers) && config.AllowedUserPageUsers.length > 0) {
                // Store allowed users to be applied when multi-select is initialized
                // (loadAllowedUsersMultiSelect will apply these after loading users)
                page._pendingAllowedUserPageUsers = config.AllowedUserPageUsers;
            }

            // Load external list settings
            var mdbListApiKeyEl = page.querySelector('#mdbListApiKey');
            if (mdbListApiKeyEl) {
                mdbListApiKeyEl.value = config.MdbListApiKey || '';
            }
            var traktClientIdEl = page.querySelector('#traktClientId');
            if (traktClientIdEl) {
                traktClientIdEl.value = config.TraktClientId || '';
            }
            var tmdbApiKeyEl = page.querySelector('#tmdbApiKey');
            if (tmdbApiKeyEl) {
                tmdbApiKeyEl.value = config.TmdbApiKey || '';
            }
            var listenBrainzUserTokenEl = page.querySelector('#listenBrainzUserToken');
            if (listenBrainzUserTokenEl) {
                listenBrainzUserTokenEl.value = config.ListenBrainzUserToken || '';
            }
            var scrobServerUrlEl = page.querySelector('#scrobServerUrl');
            if (scrobServerUrlEl) {
                scrobServerUrlEl.value = config.ScrobServerUrl || '';
            }
            var scrobApiKeyEl = page.querySelector('#scrobApiKey');
            if (scrobApiKeyEl) {
                scrobApiKeyEl.value = config.ScrobApiKey || '';
            }

            // Load User-Agent settings
            var userAgentModeEl = page.querySelector('#userAgentMode');
            if (userAgentModeEl) {
                userAgentModeEl.value = config.UserAgentMode || 'Default';
                if (!userAgentModeEl.dataset.changeListenerAdded) {
                    userAgentModeEl.dataset.changeListenerAdded = 'true';
                    userAgentModeEl.addEventListener('change', function () {
                        SmartLists.updateUserAgentContainers(page);
                    });
                }
            }
            var customUserAgentEl = page.querySelector('#customUserAgent');
            if (customUserAgentEl) {
                customUserAgentEl.value = config.CustomUserAgent || '';
            }
            var clonedUserAgentDisplayEl = page.querySelector('#clonedUserAgentDisplay');
            if (clonedUserAgentDisplayEl) {
                clonedUserAgentDisplayEl.textContent = config.ClonedUserAgent || 'Not captured yet - save the settings to capture it.';
            }
            SmartLists.updateUserAgentContainers(page);

            // Auto Clone: keep the stored browser User-Agent current on every admin page load.
            // The handle is kept so saveConfiguration can wait it out - both this and a save are
            // read-modify-write cycles over the whole config, so overlapping them loses one side.
            if (config.UserAgentMode === 'AutoClone' && config.ClonedUserAgent !== navigator.userAgent) {
                SmartLists.pendingAutoCloneWrite = SmartLists.getApiClient().getPluginConfiguration(SmartLists.getPluginId()).then(function (freshConfig) {
                    freshConfig.ClonedUserAgent = navigator.userAgent;
                    return SmartLists.getApiClient().updatePluginConfiguration(SmartLists.getPluginId(), freshConfig);
                }).then(function () {
                    if (clonedUserAgentDisplayEl) {
                        clonedUserAgentDisplayEl.textContent = navigator.userAgent;
                    }
                }).catch(function (err) {
                    console.error('Failed to auto-clone User-Agent:', err);
                });
            }

            // Load backup settings
            var backupEnabledEl = page.querySelector('#backupEnabled');
            if (backupEnabledEl) {
                backupEnabledEl.checked = config.BackupEnabled || false;
            }

            var backupRetentionEl = page.querySelector('#backupRetentionCount');
            if (backupRetentionEl) {
                backupRetentionEl.value = config.BackupRetentionCount !== undefined && config.BackupRetentionCount !== null ? config.BackupRetentionCount : 7;
            }

            var backupPathEl = page.querySelector('#backupCustomPath');
            if (backupPathEl) {
                backupPathEl.value = config.BackupCustomPath || '';
            }

            // Load schedule configuration values
            const defaultScheduleTriggerElement = page.querySelector('#defaultScheduleTrigger');
            if (defaultScheduleTriggerElement) {
                // DefaultScheduleTrigger is nullable enum - null means no schedule
                defaultScheduleTriggerElement.value = config.DefaultScheduleTrigger || '';

                // Event listener is already added in populateStaticSelects to avoid duplication

                // Update containers based on current value
                SmartLists.updateDefaultScheduleContainers(page, defaultScheduleTriggerElement.value);
            }

            const defaultScheduleTimeElement = page.querySelector('#defaultScheduleTime');
            if (defaultScheduleTimeElement && config.DefaultScheduleTime) {
                // Parse time from "HH:mm:ss" format and convert to "HH:mm" for the select
                const timeParts = config.DefaultScheduleTime.split(':');
                if (timeParts.length >= 2) {
                    const timeValue = timeParts[0] + ':' + timeParts[1];
                    defaultScheduleTimeElement.value = timeValue;
                }
            }

            const defaultScheduleDayOfWeekElement = page.querySelector('#defaultScheduleDayOfWeek');
            if (defaultScheduleDayOfWeekElement && config.DefaultScheduleDayOfWeek !== undefined) {
                defaultScheduleDayOfWeekElement.value = SmartLists.convertDayOfWeekToValue(config.DefaultScheduleDayOfWeek);
            }

            const defaultScheduleDayOfMonthElement = page.querySelector('#defaultScheduleDayOfMonth');
            if (defaultScheduleDayOfMonthElement && config.DefaultScheduleDayOfMonth !== undefined) {
                defaultScheduleDayOfMonthElement.value = config.DefaultScheduleDayOfMonth.toString();
            }

            const defaultScheduleMonthElement = page.querySelector('#defaultScheduleMonth');
            if (defaultScheduleMonthElement && config.DefaultScheduleMonth !== undefined) {
                defaultScheduleMonthElement.value = config.DefaultScheduleMonth.toString();
            }

            const defaultScheduleIntervalElement = page.querySelector('#defaultScheduleInterval');
            if (defaultScheduleIntervalElement && config.DefaultScheduleInterval) {
                defaultScheduleIntervalElement.value = config.DefaultScheduleInterval;
            }

            // Update preview after loading configuration
            SmartLists.updatePlaylistNamePreview(page);

            Dashboard.hideLoadingMsg();
        }).catch(function (err) {
            console.error('Error loading configuration:', err);
            Dashboard.hideLoadingMsg();
        });
    };

    SmartLists.saveConfiguration = function (page) {
        Dashboard.showLoadingMsg();
        const apiClient = SmartLists.getApiClient();
        // Wait out an in-flight Auto Clone write before reading: its snapshot predates this save,
        // so letting it land afterwards would revert everything saved here.
        Promise.resolve(SmartLists.pendingAutoCloneWrite).catch(function () { }).then(function () {
            return apiClient.getPluginConfiguration(SmartLists.getPluginId());
        }).then(function (config) {
            // Handle DefaultSortBy with ignore articles checkbox
            let sortBy = page.querySelector('#defaultSortBy').value;
            const ignoreArticlesCheckbox = page.querySelector('#defaultIgnoreArticles');

            if ((sortBy === 'Name' || sortBy === 'SeriesName') && ignoreArticlesCheckbox && ignoreArticlesCheckbox.checked) {
                sortBy = sortBy + ' (Ignore Articles)';
            }

            config.DefaultSortBy = sortBy;
            config.DefaultSortOrder = page.querySelector('#defaultSortOrder').value;
            config.DefaultListType = page.querySelector('#defaultListType').value;

            const defaultMediaTypes = SmartLists.getSelectedItems ? SmartLists.getSelectedItems(page, 'defaultMediaTypesMultiSelect', 'default-media-types-checkbox') : [];
            config.DefaultMediaTypes = defaultMediaTypes && defaultMediaTypes.length > 0 ? defaultMediaTypes : null;

            config.DefaultMakePublic = page.querySelector('#defaultMakePublic').checked;
            const defaultMinItemsInput = page.querySelector('#defaultMinItems') ? page.querySelector('#defaultMinItems').value : '';
            config.DefaultMinItems = defaultMinItemsInput === '' ? null : parseInt(defaultMinItemsInput, 10);
            config.ShowSmartListBadge = page.querySelector('#showSmartListBadge').checked;
            const defaultMaxItemsInput = page.querySelector('#defaultMaxItems').value;
            if (defaultMaxItemsInput === '') {
                config.DefaultMaxItems = 500;
            } else {
                const parsedValue = parseInt(defaultMaxItemsInput);
                config.DefaultMaxItems = isNaN(parsedValue) ? 500 : parsedValue;
            }

            const defaultMaxPlayTimeMinutesInput = page.querySelector('#defaultMaxPlayTimeMinutes').value;
            if (defaultMaxPlayTimeMinutesInput === '') {
                config.DefaultMaxPlayTimeMinutes = 0;
            } else {
                const parsedValue = parseInt(defaultMaxPlayTimeMinutesInput);
                config.DefaultMaxPlayTimeMinutes = isNaN(parsedValue) ? 0 : parsedValue;
            }

            config.DefaultAutoRefresh = page.querySelector('#defaultAutoRefresh').value || 'OnLibraryChanges';

            // Save default schedule settings
            // DefaultScheduleTrigger is nullable ScheduleTrigger enum - send null for empty, otherwise the enum value
            const defaultScheduleTriggerValue = page.querySelector('#defaultScheduleTrigger').value;
            config.DefaultScheduleTrigger = defaultScheduleTriggerValue === '' ? null : (defaultScheduleTriggerValue || null);

            // DefaultScheduleTime is TimeSpan - send in format "HH:mm:ss" or "HH:mm:ss.fffffff"
            const defaultScheduleTimeValue = page.querySelector('#defaultScheduleTime').value;
            if (defaultScheduleTimeValue) {
                // Parse HH:mm format and convert to HH:mm:ss
                const timeParts = defaultScheduleTimeValue.split(':');
                const hours = parseInt(timeParts[0] || '0', 10);
                const minutes = parseInt(timeParts[1] || '0', 10);
                // Manual padding for ES5 compatibility
                const hoursStr = hours < 10 ? '0' + hours : hours.toString();
                const minutesStr = minutes < 10 ? '0' + minutes : minutes.toString();
                config.DefaultScheduleTime = hoursStr + ':' + minutesStr + ':00';
            } else {
                config.DefaultScheduleTime = '00:00:00';
            }

            // DefaultScheduleDayOfWeek is DayOfWeek enum (not nullable) - default to 0 (Sunday) if empty
            const defaultScheduleDayOfWeekValue = page.querySelector('#defaultScheduleDayOfWeek').value;
            config.DefaultScheduleDayOfWeek = defaultScheduleDayOfWeekValue ? parseInt(defaultScheduleDayOfWeekValue, 10) : 0;

            // DefaultScheduleDayOfMonth is int (not nullable) - default to 1 if empty
            const defaultScheduleDayOfMonthValue = page.querySelector('#defaultScheduleDayOfMonth').value;
            config.DefaultScheduleDayOfMonth = defaultScheduleDayOfMonthValue ? parseInt(defaultScheduleDayOfMonthValue, 10) : 1;

            // DefaultScheduleMonth is int (not nullable) - default to 1 (January) if empty
            const defaultScheduleMonthValue = page.querySelector('#defaultScheduleMonth').value;
            config.DefaultScheduleMonth = defaultScheduleMonthValue ? parseInt(defaultScheduleMonthValue, 10) : 1;

            // DefaultScheduleInterval is TimeSpan - send in format "HH:mm:ss" or "d.HH:mm:ss"
            const defaultScheduleIntervalValue = page.querySelector('#defaultScheduleInterval').value;
            if (defaultScheduleIntervalValue) {
                // Parse interval format (e.g., "15" = minutes, "1:00" = hours:minutes)
                // Convert to TimeSpan format "HH:mm:ss"
                const intervalParts = defaultScheduleIntervalValue.split(':');
                if (intervalParts.length === 1) {
                    // Just minutes (e.g., "15")
                    const minutes = parseInt(intervalParts[0], 10);
                    const hours = Math.floor(minutes / 60);
                    const remainingMinutes = minutes % 60;
                    // Manual padding for ES5 compatibility
                    const hoursStr = hours < 10 ? '0' + hours : hours.toString();
                    const minutesStr = remainingMinutes < 10 ? '0' + remainingMinutes : remainingMinutes.toString();
                    config.DefaultScheduleInterval = hoursStr + ':' + minutesStr + ':00';
                } else if (intervalParts.length === 2) {
                    // Hours:minutes format (e.g., "1:00")
                    const hours = parseInt(intervalParts[0], 10);
                    const minutes = parseInt(intervalParts[1], 10);
                    // Manual padding for ES5 compatibility
                    const hoursStr = hours < 10 ? '0' + hours : hours.toString();
                    const minutesStr = minutes < 10 ? '0' + minutes : minutes.toString();
                    config.DefaultScheduleInterval = hoursStr + ':' + minutesStr + ':00';
                } else {
                    // Already in correct format or invalid - use as-is
                    config.DefaultScheduleInterval = defaultScheduleIntervalValue;
                }
            } else {
                // Default to 15 minutes if empty
                config.DefaultScheduleInterval = '00:15:00';
            }

            // Allow empty strings for prefix and suffix
            const prefixValue = page.querySelector('#playlistNamePrefix').value;
            const suffixValue = page.querySelector('#playlistNameSuffix').value;
            config.PlaylistNamePrefix = prefixValue;
            config.PlaylistNameSuffix = suffixValue;

            // Save processing batch size setting
            const processingBatchSizeInput = page.querySelector('#processingBatchSize').value;
            if (processingBatchSizeInput === '') {
                config.ProcessingBatchSize = 300;
            } else {
                const parsedValue = parseInt(processingBatchSizeInput, 10);
                config.ProcessingBatchSize = (isNaN(parsedValue) || parsedValue <= 0) ? 300 : parsedValue;
            }

            // Save enable user page setting
            const enableUserPageCheckbox = page.querySelector('#enableUserPage');
            config.EnableUserPage = enableUserPageCheckbox ? enableUserPageCheckbox.checked : true;

            // Save allowed users for user page access
            const allowedUserIds = SmartLists.getSelectedItems ? SmartLists.getSelectedItems(page, 'allowedUsersMultiSelect', 'allowed-users-checkbox') : [];
            config.AllowedUserPageUsers = allowedUserIds && allowedUserIds.length > 0 ? allowedUserIds : null;

            // Save external list settings
            var mdbListApiKeyInput = page.querySelector('#mdbListApiKey');
            config.MdbListApiKey = mdbListApiKeyInput ? (mdbListApiKeyInput.value.trim() || null) : null;
            var traktClientIdInput = page.querySelector('#traktClientId');
            config.TraktClientId = traktClientIdInput ? (traktClientIdInput.value.trim() || null) : null;
            var tmdbApiKeyInput = page.querySelector('#tmdbApiKey');
            config.TmdbApiKey = tmdbApiKeyInput ? (tmdbApiKeyInput.value.trim() || null) : null;
            var listenBrainzUserTokenInput = page.querySelector('#listenBrainzUserToken');
            config.ListenBrainzUserToken = listenBrainzUserTokenInput ? (listenBrainzUserTokenInput.value.trim() || null) : null;
            var scrobServerUrlInput = page.querySelector('#scrobServerUrl');
            config.ScrobServerUrl = scrobServerUrlInput ? (scrobServerUrlInput.value.trim() || null) : null;
            var scrobApiKeyInput = page.querySelector('#scrobApiKey');
            config.ScrobApiKey = scrobApiKeyInput ? (scrobApiKeyInput.value.trim() || null) : null;

            // Save User-Agent settings
            var userAgentModeInput = page.querySelector('#userAgentMode');
            config.UserAgentMode = userAgentModeInput ? userAgentModeInput.value : 'Default';
            var customUserAgentInput = page.querySelector('#customUserAgent');
            config.CustomUserAgent = customUserAgentInput ? (customUserAgentInput.value.trim() || null) : null;
            if (config.UserAgentMode === 'Clone' || config.UserAgentMode === 'AutoClone') {
                config.ClonedUserAgent = navigator.userAgent;
                var clonedUserAgentDisplaySpan = page.querySelector('#clonedUserAgentDisplay');
                if (clonedUserAgentDisplaySpan) {
                    clonedUserAgentDisplaySpan.textContent = navigator.userAgent;
                }
            }

            // Save backup settings
            var backupEnabledCheckbox = page.querySelector('#backupEnabled');
            config.BackupEnabled = backupEnabledCheckbox ? backupEnabledCheckbox.checked : false;

            var backupRetentionInput = page.querySelector('#backupRetentionCount');
            if (backupRetentionInput && backupRetentionInput.value) {
                var parsedRetention = parseInt(backupRetentionInput.value, 10);
                config.BackupRetentionCount = (isNaN(parsedRetention) || parsedRetention < 1) ? 7 : parsedRetention;
            } else {
                config.BackupRetentionCount = 7;
            }

            var backupPathInput = page.querySelector('#backupCustomPath');
            config.BackupCustomPath = backupPathInput ? (backupPathInput.value.trim() || null) : null;

            apiClient.updatePluginConfiguration(SmartLists.getPluginId(), config).then(function () {
                Dashboard.hideLoadingMsg();
                SmartLists.showNotification('Configuration saved successfully.', 'success');
                window.scrollTo({ top: 0, behavior: 'smooth' });
            }).catch(function (err) {
                console.error('Error saving configuration:', err);
                Dashboard.hideLoadingMsg();
                SmartLists.showNotification('Failed to save configuration: ' + err.message, 'error');
            });
        }).catch(function (err) {
            console.error('Error loading configuration for save:', err);
            Dashboard.hideLoadingMsg();
            SmartLists.showNotification('Failed to load configuration: ' + err.message, 'error');
        });
    };

    SmartLists.refreshAllPlaylists = function () {
        // The admin page says at once that the refresh has started and points at the status page.
        // The user page waits for the answer instead: its endpoint leaves out disabled lists and
        // collections the user may not manage, and says how many it queued and skipped. The mode is
        // read once here: it is a global that changes when the other page is opened while the request
        // is still running.
        var isUserPage = SmartLists.IS_USER_PAGE;
        if (!isUserPage) {
            var statusLink = SmartLists.createStatusPageLink('status page');
            SmartLists.showNotification('List refresh started, check the ' + statusLink + ' for progress.', 'info', { html: true });
        }

        // Start the refresh operation (fire and forget - status page will show progress)
        SmartLists.getApiClient().ajax({
            type: "POST",
            url: SmartLists.getApiClient().getUrl(SmartLists.ENDPOINTS.refreshDirect),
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
            if (!isUserPage) {
                // Success - operations are queued and will be processed in the background
                // No success notification needed since status page shows progress
                return;
            }
            return response.json().then(function (result) {
                SmartLists.showNotification(result.message, result.queuedCount > 0 ? 'info' : 'warning');
            });
        }).catch(async function (err) {
            // Extract error message using utility function
            const errorMessage = await SmartLists.extractErrorMessage(
                err,
                'An unexpected error occurred, check the logs for more details.'
            );

            SmartLists.showNotification('Failed to refresh all lists: ' + errorMessage, 'error');
        });
    };

    // ===== STYLING =====
    SmartLists.applyCustomStyles = function () {
        // Check if styles are already added
        if (document.getElementById('smartlists-custom-styles')) {
            return;
        }

        // Load multi-select CSS file
        const multiSelectLink = document.createElement('link');
        multiSelectLink.rel = 'stylesheet';
        multiSelectLink.href = 'configurationpage?name=config-multi-select.css';
        document.head.appendChild(multiSelectLink);

        const style = document.createElement('style');
        style.id = 'smartlists-custom-styles';
        style.textContent = `
            select.emby-select, select[is="emby-select"] {
                -webkit-appearance: none;
                -moz-appearance: none;
                appearance: none;
                background-image: url("data:image/svg+xml,%3csvg xmlns='http://www.w3.org/2000/svg' fill='%23e0e0e0' viewBox='0 0 24 24'%3e%3cpath d='M7 10l5 5 5-5z'/%3e%3c/svg%3e");
                background-repeat: no-repeat;
                background-position: right 0.7em top 50%;
                background-size: 1.2em auto;
                padding-right: 1em !important;
            }
            
            /* Field group styling */
            optgroup {
                font-weight: bold;
                font-size: 0.9em;
                background: var(--jf-palette-background-paper);
                padding: 0.2em 0;
                margin-top: 0.3em;
            }

            optgroup option {
                font-weight: normal;
                font-size: 1em;
                background: inherit;
                padding-left: 1em;
            }
            
            /* Hide native search input clear button to avoid double X with our custom clear button */
            #playlistSearchInput::-webkit-search-cancel-button,
            #playlistSearchInput::-webkit-search-cancel-decoration,
            #playlistSearchInput::-webkit-search-results-button,
            #playlistSearchInput::-webkit-search-results-decoration {
                -webkit-appearance: none !important;
                appearance: none !important;
                display: none !important;
            }
            
            /* Style danger/delete buttons to be red */
            .SmartListsConfigurationPage .emby-button.danger,
            .SmartListsConfigurationPage .emby-button.button-delete {
                background-color: var(--jf-palette-error-main) !important;
                border-color: var(--jf-palette-error-main) !important;
            }

            /* Responsive rule rows for mobile */
            @media (max-width: 768px) {
                .rule-row .input-group {
                    flex-wrap: wrap !important;
                }

                .rule-row .input-group .rule-field-select,
                .rule-row .input-group .searchable-select-container {
                    flex: 1 1 calc(50% - 0.25em) !important;
                    min-width: 0 !important;
                }

                .rule-row .input-group .rule-operator-select {
                    flex: 1 1 calc(50% - 0.25em) !important;
                    min-width: 0 !important;
                }

                .rule-row .input-group .rule-value-container {
                    flex: 1 1 100% !important;
                    order: 3 !important;
                }

                .rule-row .input-group .rule-actions {
                    flex: 0 0 auto !important;
                    order: 4 !important;
                    margin-left: auto !important;
                    margin-top: 0.5em !important;
                }
            }

            /* Responsive playlist header - hide elements on small screens */
            @media (max-width: 550px) {
                .playlist-header-right .playlist-type-label,
                .playlist-header-right .playlist-header-divider:first-child {
                    display: none !important;
                }
            }

            @media (max-width: 450px) {
                .playlist-header-left .playlist-stats,
                .playlist-header-left .playlist-status-divider {
                    display: none !important;
                }
            }

            /* Ensure playlist cards don't clip the kebab menu */
            .playlist-card {
                overflow: visible !important;
            }

            .playlist-card .playlist-header {
                overflow: visible !important;
            }

            .playlist-card .playlist-header-right {
                overflow: visible !important;
            }

            /* Quick action buttons in collapsed header */
            .playlist-quick-actions {
                display: flex;
                align-items: center;
                gap: 0.25em;
                margin-left: 0.5em;
                margin-right: 0;
            }

            .playlist-quick-action-btn {
                background: transparent;
                border: none;
                color: var(--jf-palette-text-secondary);
                cursor: pointer;
                padding: 0.4em;
                border-radius: 50%;
                display: flex;
                align-items: center;
                justify-content: center;
                transition: background-color 0.15s ease, color 0.15s ease;
                min-width: 36px;
                min-height: 36px;
            }

            .playlist-quick-action-btn:hover {
                background: var(--jf-palette-action-hover);
                color: var(--jf-palette-text-primary);
            }

            .playlist-quick-action-btn:focus {
                outline: none;
                background: var(--jf-palette-action-focus);
            }

            .playlist-quick-action-btn .material-icons {
                font-size: 1.25em;
            }

            /* Kebab dropdown menu */
            .playlist-kebab-container {
                position: relative;
            }

            .playlist-kebab-menu {
                position: absolute;
                top: 100%;
                right: 0;
                min-width: 150px;
                background: color-mix(in srgb, var(--jf-palette-background-paper) 95%, transparent);
                border: 1px solid var(--jf-palette-divider);
                box-shadow: 0 4px 12px rgba(0, 0, 0, 0.3);
                z-index: 1000;
                display: none;
                backdrop-filter: blur(8px);
                overflow: hidden;
                margin-top: 0.25em;
            }

            .playlist-kebab-menu.open {
                display: block;
            }

            .playlist-kebab-menu-item {
                display: flex;
                align-items: center;
                gap: 0.75em;
                padding: 0.65em 1em;
                color: var(--jf-palette-text-primary);
                cursor: pointer;
                transition: background-color 0.15s ease;
                border: none;
                background: transparent;
                width: 100%;
                text-align: left;
                font-size: 0.95em;
            }

            .playlist-kebab-menu-item:hover {
                background: var(--jf-palette-action-hover);
            }

            .playlist-kebab-menu-item .material-icons {
                font-size: 1.2em;
                opacity: 0.8;
            }

            .playlist-kebab-menu-item.danger {
                color: var(--jf-palette-error-light);
            }

            .playlist-kebab-menu-item.danger .material-icons {
                color: var(--jf-palette-error-light);
            }

            .playlist-kebab-menu-item.disabled {
                opacity: 0.4;
                cursor: not-allowed;
            }

            .playlist-kebab-menu-divider {
                height: 1px;
                background: var(--jf-palette-divider);
                margin: 0.25em 0;
            }
        `;
        document.head.appendChild(style);
    };

    // ===== CLEANUP =====
    SmartLists.cleanupAllEventListeners = function (page) {
        // Clean up rule event listeners
        const allRules = page.querySelectorAll('.rule-row');
        allRules.forEach(function (rule) {
            if (SmartLists.cleanupRuleEventListeners) {
                SmartLists.cleanupRuleEventListeners(rule);
            }
        });

        // Clean up modal listeners
        const deleteModal = page.querySelector('#delete-confirm-modal');
        if (deleteModal) {
            SmartLists.cleanupModalListeners(deleteModal);
        }
        const refreshModal = page.querySelector('#refresh-confirm-modal');
        if (refreshModal) {
            SmartLists.cleanupModalListeners(refreshModal);
        }

        // Cleanup user multi-select listeners
        if (SmartLists.cleanupUserMultiSelect) {
            SmartLists.cleanupUserMultiSelect(page);
        }

        // Clean up page event listeners
        if (page._pageAbortController) {
            page._pageAbortController.abort();
            page._pageAbortController = null;
        }

        // Clean up tab listeners
        if (page._tabAbortController) {
            page._tabAbortController.abort();
            page._tabAbortController = null;
        }

        // Clean up search timeout
        if (page._searchTimeout) {
            clearTimeout(page._searchTimeout);
            page._searchTimeout = null;
        }

        // Clean up media type debounce timer
        if (page._mediaTypeUpdateTimer) {
            clearTimeout(page._mediaTypeUpdateTimer);
            page._mediaTypeUpdateTimer = null;
        }

        // Abort media type checkbox listeners
        if (page._mediaTypeAbortController) {
            page._mediaTypeAbortController.abort();
            page._mediaTypeAbortController = null;
        }

        // Stop status polling timers
        if (window.SmartLists && window.SmartLists.Status) {
            window.SmartLists.Status.stopPolling();
            if (window.SmartLists.Status.stopAggressivePolling) {
                window.SmartLists.Status.stopAggressivePolling();
            }
        }

        // Clean up notification timer
        if (SmartLists.clearNotification) {
            SmartLists.clearNotification();
        }

        // Clean up navigation listeners
        const navContainer = page.querySelector('.localnav');
        if (navContainer) {
            // Clean up navigation click listeners via AbortController
            if (navContainer._navAbortController) {
                try {
                    navContainer._navAbortController.abort();
                } catch (e) {
                    console.warn('Failed to abort navigation listeners:', e);
                }
                navContainer._navAbortController = null;
            }

            // Note: No popstate listener to clean up

            navContainer._navInitialized = false;
        }

        // Reset page-specific initialization flags and edit state
        page._pageInitialized = false;
        page._initializationInProgress = false;
        page._tabListenersInitialized = false;
        page._editMode = false;
        page._editingPlaylistId = null;
        page._loadingPlaylists = false;
        page._allPlaylists = null; // Clear stored playlist data
    };

    // ===== PAGE EVENT LISTENERS =====
    document.addEventListener('pageshow', function () {
        const page = document.querySelector('.SmartListsConfigurationPage');
        if (page && page.classList && page.classList.contains('SmartListsConfigurationPage')) {
            if (SmartLists.setPageContext) {
                SmartLists.setPageContext(page);
            }

            // Clean up any persisted inline styles from browser back/forward navigation
            // This fixes the issue where navigating back from user page leaves elements hidden
            const elementsWithInlineDisplay = page.querySelectorAll('[style*="display"]');
            elementsWithInlineDisplay.forEach(function(el) {
                // Only remove inline display styles, not other inline styles
                if (el.style.display) {
                    // Check if this element should have controlled visibility
                    const hasVisibilityClass = el.classList.contains('playlist-only-field') ||
                                              el.classList.contains('collection-only-field') ||
                                              el.classList.contains('playlist-only-description') ||
                                              el.classList.contains('collection-only-description') ||
                                              el.classList.contains('playlist-only-label') ||
                                              el.classList.contains('collection-only-label') ||
                                              el.id === 'publicCheckboxContainer';
                    
                    if (hasVisibilityClass) {
                        el.style.removeProperty('display');
                    }
                }
            });
            
            SmartLists.initPage(page);

            // Re-apply list type visibility after cleanup
            if (page._pageInitialized) {
                SmartLists.handleListTypeChange(page);
                // bfcache can restore the fold body/icon out of sync
                const advBody = page.querySelector('#advanced-options-body');
                if (advBody && SmartLists.toggleAdvancedOptions) {
                    SmartLists.toggleAdvancedOptions(page, advBody.style.display !== 'none');
                }
                // Reload backup list when navigating back to the page (admin pages only)
                if (!SmartLists.IS_USER_PAGE && SmartLists.loadBackupList) {
                    SmartLists.loadBackupList();
                }
            }
        }
    });

    // Fallback initialization for pages loaded directly (not via Jellyfin navigation)
    // This handles the case where pageshow doesn't fire for custom plugin pages
    document.addEventListener('DOMContentLoaded', function () {
        const page = document.querySelector('.SmartListsConfigurationPage');
        if (page && !page._pageInitialized) {
            SmartLists.initPage(page);
        }
    });

    // Clean up all event listeners when page is hidden/unloaded
    document.addEventListener('pagehide', function (e) {
        const page = e.target;
        if (page && page.classList && page.classList.contains('SmartListsConfigurationPage')) {
            SmartLists.cleanupAllEventListeners(page);
        }
    });

    // ===== LIST TYPE CHANGE HANDLER =====
    // Show bumper detail controls only when a bumper media type is chosen;
    // hide the whole section for collections.
    SmartLists.updateBumperSectionVisibility = function (page) {
        var section = page.querySelector('#bumper-section');
        if (!section) { return; }
        var listType = SmartLists.getElementValue(page, '#listType', 'Playlist');
        section.style.display = (listType === 'Collection') ? 'none' : '';
        var mediaTypeSelect = page.querySelector('#bumperMediaType');
        var enabled = !!(mediaTypeSelect && mediaTypeSelect.value);
        section.querySelectorAll('.bumper-detail').forEach(function (el) {
            el.style.display = enabled ? '' : 'none';
        });
    };

    SmartLists.handleListTypeChange = function (page) {
        const listTypeSelect = page.querySelector('#listType');
        if (!listTypeSelect) return;

        const listType = listTypeSelect.value;
        const isCollection = listType === 'Collection';

        // Show/hide playlist-only fields
        const playlistOnlyFields = page.querySelectorAll('.playlist-only-field');
        playlistOnlyFields.forEach(function (field) {
            if (isCollection) {
                field.style.display = 'none';
            } else {
                // Remove inline style to prevent persistence across page navigations
                field.style.removeProperty('display');
            }
        });

        // Show/hide collection-only fields
        const collectionOnlyFields = page.querySelectorAll('.collection-only-field');
        collectionOnlyFields.forEach(function (field) {
            if (isCollection) {
                field.style.removeProperty('display');
            } else {
                field.style.display = 'none';
            }
        });

        // Show/hide playlist-only and collection-only descriptions
        const playlistOnlyDescriptions = page.querySelectorAll('.playlist-only-description');
        playlistOnlyDescriptions.forEach(function (desc) {
            if (isCollection) {
                desc.style.display = 'none';
            } else {
                desc.style.removeProperty('display');
            }
        });

        const collectionOnlyDescriptions = page.querySelectorAll('.collection-only-description');
        collectionOnlyDescriptions.forEach(function (desc) {
            if (isCollection) {
                desc.style.removeProperty('display');
            } else {
                desc.style.display = 'none';
            }
        });

        // Show/hide playlist-only and collection-only labels
        const playlistOnlyLabels = page.querySelectorAll('.playlist-only-label');
        playlistOnlyLabels.forEach(function (label) {
            if (isCollection) {
                label.style.display = 'none';
            } else {
                label.style.removeProperty('display');
            }
        });

        // Reload users with appropriate UI (single select for collections, multi-select for playlists)
        // Skip for user pages (admin-only endpoint)
        if (!SmartLists.IS_USER_PAGE) {
            // When switching types during edit mode, transfer the user selection.
            // Priority: current UI state (most accurate) > pending IDs (may be stale from earlier toggles)
            var currentEditState = SmartLists.getPageEditState(page);
            if (isCollection && SmartLists.setAllUsersSelected) {
                // Collections have no All Users concept - always clear the hidden
                // checkbox so stale checked state can't survive collection mode
                SmartLists.setAllUsersSelected(page, false);
            }
            if (isCollection && (currentEditState.editMode || currentEditState.cloneMode)) {
                // Switching to Collection: check current checkbox selection first (highest priority)
                var selectedCheckboxes = page.querySelectorAll('#userMultiSelectOptions .user-multi-select-checkbox:checked');
                if (selectedCheckboxes.length > 0) {
                    page._pendingCollectionUserId = selectedCheckboxes[0].value;
                } else if (page._pendingUserIds && Array.isArray(page._pendingUserIds) && page._pendingUserIds.length > 0) {
                    // Fall back to pending user IDs if no checkboxes selected
                    page._pendingCollectionUserId = page._pendingUserIds[0];
                }
            }
            if (!isCollection && (currentEditState.editMode || currentEditState.cloneMode)) {
                // Switching to Playlist: check current single-select value first (highest priority)
                var currentUserSelect = page.querySelector('#playlistUser');
                if (currentUserSelect && currentUserSelect.value) {
                    page._pendingUserIds = [currentUserSelect.value];
                } else if (page._pendingCollectionUserId) {
                    // Fall back to pending collection user ID if no single-select value
                    page._pendingUserIds = [page._pendingCollectionUserId];
                }
            }
            SmartLists.loadUsers(page);
        }

        // Update public checkbox visibility
        if (SmartLists.updatePublicCheckboxVisibility) {
            SmartLists.updatePublicCheckboxVisibility(page);
        }

        const collectionOnlyLabels = page.querySelectorAll('.collection-only-label');
        collectionOnlyLabels.forEach(function (label) {
            if (isCollection) {
                label.style.removeProperty('display');
            } else {
                label.style.display = 'none';
            }
        });

        // Update list type label text
        const listTypeLabel = page.querySelector('.list-type-label');
        if (listTypeLabel) {
            listTypeLabel.textContent = isCollection ? 'Collection' : 'Playlist';
        }

        // Update required attributes
        const userSelect = page.querySelector('#playlistUser');
        if (userSelect) {
            if (isCollection) {
                userSelect.setAttribute('required', 'required');
            } else {
                userSelect.removeAttribute('required');
            }
        }

        // Update submit button text
        const submitBtn = page.querySelector('#submitBtn');
        const editState = SmartLists.getPageEditState(page);
        if (submitBtn) {
            if (editState.editMode) {
                submitBtn.textContent = 'Update ' + listType;
            } else {
                submitBtn.textContent = 'Create ' + listType;
            }
        }

        // Save currently selected media types before regenerating checkboxes
        const currentlySelectedMediaTypes = SmartLists.getSelectedMediaTypes(page);

        // Update Collections options visibility for all rules when list type changes
        if (SmartLists.updateAllCollectionsOptionsVisibility) {
            SmartLists.updateAllCollectionsOptionsVisibility(page);
        }

        // Regenerate media type checkboxes to show/hide collection-only types
        if (SmartLists.generateMediaTypeCheckboxes) {
            // Set flag to prevent change handlers from firing during regeneration
            page._skipMediaTypeChangeHandlers = true;
            SmartLists.generateMediaTypeCheckboxes(page);

            // Restore previously selected media types, excluding collection-only types when switching to Playlist
            const filteredMediaTypes = currentlySelectedMediaTypes.filter(function (value) {
                // Skip collection-only media types when switching to Playlist mode
                if (!isCollection) {
                    var isCollectionOnly = SmartLists.mediaTypes.some(function (mt) {
                        return mt.Value === value && mt.CollectionOnly;
                    });
                    if (isCollectionOnly) {
                        return false;
                    }
                }
                return true;
            });

            if (filteredMediaTypes.length > 0) {
                SmartLists.setSelectedItems(page, 'mediaTypesMultiSelect', filteredMediaTypes, 'media-type-multi-select-checkbox', 'Select media types...');
            }

            // Clear flag to re-enable change handlers
            page._skipMediaTypeChangeHandlers = false;
        }

        // Update field selects when list type changes
        if (SmartLists.updateAllFieldSelects) {
            SmartLists.updateAllFieldSelects(page);
        }

        // Update visibility of parent metadata options
        if (SmartLists.updateAllTagsOptionsVisibility) {
            SmartLists.updateAllTagsOptionsVisibility(page);
        }
        if (SmartLists.updateAllStudiosOptionsVisibility) {
            SmartLists.updateAllStudiosOptionsVisibility(page);
        }
        if (SmartLists.updateAllGenresOptionsVisibility) {
            SmartLists.updateAllGenresOptionsVisibility(page);
        }
        if (SmartLists.updateAllIsFavoriteOptionsVisibility) {
            SmartLists.updateAllIsFavoriteOptionsVisibility(page);
        }
        if (SmartLists.updateAllAudioLanguagesOptionsVisibility) {
            SmartLists.updateAllAudioLanguagesOptionsVisibility(page);
        }

        // Update "Use Child Values" checkbox visibility in sort boxes when switching between Playlist/Collection
        if (SmartLists.updateUseChildValuesVisibility) {
            SmartLists.updateUseChildValuesVisibility(page);
        }
        if (SmartLists.syncRandomGroupSelectionUI) {
            SmartLists.syncRandomGroupSelectionUI(page);
        }

        // Update Include Extras checkbox visibility based on media types
        if (SmartLists.updateIncludeExtrasVisibility) {
            SmartLists.updateIncludeExtrasVisibility(page);
        }

        // Update Match alternate versions checkbox visibility based on media types
        if (SmartLists.updateMatchAlternateVersionsVisibility) {
            SmartLists.updateMatchAlternateVersionsVisibility(page);
        }

        // Update Match by members toggle visibility (container types are collection-only,
        // so switching to Playlist strips them and this hides + resets the toggle)
        if (SmartLists.updateMatchByMembersVisibility) {
            SmartLists.updateMatchByMembersVisibility(page);
        }

        // Hide the bumper section for collections (playlists only feature)
        if (SmartLists.updateBumperSectionVisibility) {
            SmartLists.updateBumperSectionVisibility(page);
        }

        // Collections are server-wide, no library loading needed
    };

})(window.SmartLists = window.SmartLists || {});

// Immediate initialization check - runs as soon as this script loads
(function() {
    // Store observer reference for cleanup
    var pageObserver = null;
    
    // Required functions that must be loaded before initialization
    var requiredFunctions = [
        'createAbortController',           // config-core.js
        'generateAutoRefreshOptions',      // config-formatters.js
        'initializeScheduleSystem',        // config-schedules.js
        'initializeVisibilityScheduleSystem', // config-schedules.js
        'addSortBox',                      // config-sorts.js
        'initializeSortSystem',            // config-sorts.js
        'initializeMultiSelect',           // config-multi-select.js
        'updateAllFieldSelects'            // config-rules.js
    ];
    
    // Check if all required dependencies are loaded
    var checkDependencies = function() {
        for (var i = 0; i < requiredFunctions.length; i++) {
            if (typeof window.SmartLists[requiredFunctions[i]] !== 'function') {
                return false;
            }
        }
        return true;
    };
    
    // Get list of missing dependencies for error reporting
    var getMissingDependencies = function() {
        var missing = [];
        for (var i = 0; i < requiredFunctions.length; i++) {
            if (typeof window.SmartLists[requiredFunctions[i]] !== 'function') {
                missing.push(requiredFunctions[i]);
            }
        }
        return missing;
    };
    
    // Disconnect the MutationObserver to prevent memory leaks
    var disconnectObserver = function() {
        if (pageObserver) {
            pageObserver.disconnect();
            pageObserver = null;
        }
    };
    
    var checkAndInit = function(retryCount, targetPage) {
        retryCount = retryCount || 0;
        var maxRetries = 30; // 30 retries × 100ms = 3 seconds total
        
        // Use the specific page element if provided, otherwise find it
        var page = targetPage || document.querySelector('.SmartListsConfigurationPage');
        if (!page) {
            return;
        }
        
        // Check if this specific page element is already initialized or initialization is in progress
        if (page._pageInitialized || page._initializationInProgress) {
            return;
        }
        
        // For user pages loaded via Plugin Pages, ensure the page is actually visible/attached
        // This prevents initializing stale elements from previous navigations
        if (!document.body.contains(page)) {
            return;
        }
        
        // Check if all dependencies are loaded
        if (!checkDependencies()) {
            if (retryCount < maxRetries) {
                // Retry after a short delay to allow all scripts to load
                setTimeout(function() {
                    checkAndInit(retryCount + 1, page);
                }, 100);
            } else {
                var missingFunctions = getMissingDependencies();
                console.error('SmartLists: Required dependencies not loaded after 3 seconds. Missing functions:', missingFunctions);
                // Initialize anyway to at least show the page
                page._initializationInProgress = true;
                window.SmartLists.initPage(page);
            }
            return;
        }
        
        // Mark initialization as in progress to prevent duplicate calls
        page._initializationInProgress = true;
        
        // Disconnect observer once we've found and are initializing our page
        disconnectObserver();
        
        // All dependencies loaded, proceed with initialization
        window.SmartLists.initPage(page);
    };
    
    // For Plugin Pages plugin - watch for when content is dynamically inserted into the DOM
    var setupMutationObserver = function() {
        // Don't set up if already exists
        if (pageObserver) {
            return;
        }
        
        var MutationObserver = window.MutationObserver || window.WebKitMutationObserver;
        if (!MutationObserver) {
            return;
        }
        
        pageObserver = new MutationObserver(function(mutations) {
            mutations.forEach(function(mutation) {
                if (mutation.addedNodes && mutation.addedNodes.length > 0) {
                    for (var i = 0; i < mutation.addedNodes.length; i++) {
                        var node = mutation.addedNodes[i];
                        var pageElement = null;
                        
                        // Check if our page was added
                        if (node.classList && node.classList.contains('SmartListsConfigurationPage')) {
                            pageElement = node;
                        }
                        // Also check descendants in case page is nested
                        else if (node.querySelector && node.querySelector('.SmartListsConfigurationPage')) {
                            pageElement = node.querySelector('.SmartListsConfigurationPage');
                        }
                        
                        if (pageElement) {
                            // Pass the specific page element to checkAndInit
                            checkAndInit(0, pageElement);
                            return;
                        }
                    }
                }
            });
        });
        
        // Observe the document body for added nodes
        pageObserver.observe(document.body, {
            childList: true,
            subtree: true
        });
    };
    
    // Standard page events for normal Jellyfin page navigation
    // Note: pageshow event target is the document, so we need to query for our page element
    document.addEventListener('pageshow', function (e) {
        var page = document.querySelector('.SmartListsConfigurationPage');
        if (page && !page._pageInitialized && !page._initializationInProgress) {
            checkAndInit(0, page);
        }
    });
    
    document.addEventListener('viewshow', function (e) {
        var page = e.detail && e.detail.element;
        if (page && page.classList && page.classList.contains('SmartListsConfigurationPage')) {
            checkAndInit(0, page);
        }
    });
    
    // Try immediate initialization for standard page loads
    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', function() {
            checkAndInit();
            setupMutationObserver();
        });
    } else {
        checkAndInit();
        setupMutationObserver();
    }
})();
