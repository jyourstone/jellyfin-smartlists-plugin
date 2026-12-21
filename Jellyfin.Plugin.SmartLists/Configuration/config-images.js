(function (SmartLists) {
    'use strict';

    // Valid image types (in display order)
    var VALID_IMAGE_TYPES = [
        { value: 'Primary', label: 'Primary (Cover)' },
        { value: 'Art', label: 'Clearart' },
        { value: 'Backdrop', label: 'Backdrop' },
        { value: 'Banner', label: 'Banner' },
        { value: 'Box', label: 'Box' },
        { value: 'BoxRear', label: 'Box (rear)' },
        { value: 'Disc', label: 'Disc' },
        { value: 'Logo', label: 'Logo' },
        { value: 'Menu', label: 'Menu' },
        { value: 'Thumb', label: 'Thumb' }
    ];

    // Track pending images for upload
    var existingImages = {};
    var currentSmartListId = null;

    // Track images marked for deletion (imageType -> true)
    var pendingImageDeletions = {};

    // Generate unique ID for image rows
    var imageRowCounter = 0;

    /**
     * Get image types that are already used (either existing or pending upload).
     * @param {Element} page - The page element
     * @returns {Array} Array of image type values that are already in use
     */
    function getUsedImageTypes(page) {
        var usedTypes = [];
        var container = page.querySelector('#custom-images-container');
        if (!container) {
            return usedTypes;
        }

        var rows = container.querySelectorAll('.image-upload-row');
        for (var i = 0; i < rows.length; i++) {
            var row = rows[i];
            var typeSelect = row.querySelector('.image-type-select');
            if (typeSelect && typeSelect.value) {
                usedTypes.push(typeSelect.value);
            }
        }

        return usedTypes;
    }

    /**
     * Get available image types for upload (excluding already used types).
     * @param {Element} page - The page element
     * @param {string} currentType - Optional current type to always include (for editing existing)
     * @returns {Array} Array of available image type objects
     */
    function getAvailableImageTypes(page, currentType) {
        var usedTypes = getUsedImageTypes(page);
        return VALID_IMAGE_TYPES.filter(function(type) {
            // Always include the current type (for existing images)
            if (currentType && type.value === currentType) {
                return true;
            }
            // Exclude types that are already used
            return usedTypes.indexOf(type.value) === -1;
        });
    }

    /**
     * Update all image type dropdowns to reflect currently used types.
     * @param {Element} page - The page element
     */
    function updateImageTypeDropdowns(page) {
        var container = page.querySelector('#custom-images-container');
        if (!container) {
            return;
        }

        var rows = container.querySelectorAll('.image-upload-row');
        for (var i = 0; i < rows.length; i++) {
            var row = rows[i];
            var typeSelect = row.querySelector('.image-type-select');
            if (!typeSelect || typeSelect.disabled) {
                continue; // Skip disabled selects (existing images)
            }

            var currentValue = typeSelect.value;
            var availableTypes = getAvailableImageTypes(page, currentValue);

            // Rebuild options
            typeSelect.innerHTML = '';
            for (var j = 0; j < availableTypes.length; j++) {
                var type = availableTypes[j];
                var option = document.createElement('option');
                option.value = type.value;
                option.textContent = type.label;
                if (type.value === currentValue) {
                    option.selected = true;
                }
                typeSelect.appendChild(option);
            }
        }

        // Update "Add Image" button visibility
        updateAddImageButtonVisibility(page);
    }

    /**
     * Hide "Add Image" button if all image types are used.
     * @param {Element} page - The page element
     */
    function updateAddImageButtonVisibility(page) {
        var addBtn = page.querySelector('#addImageBtn');
        if (!addBtn) {
            return;
        }

        var availableTypes = getAvailableImageTypes(page, null);
        if (availableTypes.length === 0) {
            addBtn.style.display = 'none';
        } else {
            addBtn.style.display = '';
        }
    }

    /**
     * Initialize the custom images container
     */
    SmartLists.initCustomImagesContainer = function (page) {
        var container = page.querySelector('#custom-images-container');
        if (container) {
            container.innerHTML = '';
        }
        existingImages = {};
        currentSmartListId = null;
        pendingImageDeletions = {};
        imageRowCounter = 0;

        // Show the Add Image button (it may have been hidden if all types were used)
        updateAddImageButtonVisibility(page);
    };

    /**
     * Add a new image upload row
     */
    SmartLists.addImageRow = function (page, existingImage) {
        var container = page.querySelector('#custom-images-container');
        if (!container) {
            return;
        }

        var rowId = 'image-row-' + (++imageRowCounter);
        var isExisting = existingImage && existingImage.fileName;

        // Get available image types (excluding already used ones, but including current type for existing)
        var currentType = isExisting ? existingImage.imageType : null;
        var typesForDropdown = getAvailableImageTypes(page, currentType);

        // Don't add a row if no types are available
        if (typesForDropdown.length === 0) {
            SmartLists.showNotification('All image types are already in use.', 'warning');
            return;
        }

        // Create the row element
        var row = document.createElement('div');
        row.id = rowId;
        row.className = 'image-upload-row' + (isExisting ? '' : ' paperList');
        SmartLists.applyStyles(row, {
            display: 'flex',
            flexWrap: isExisting ? 'nowrap' : 'wrap',
            alignItems: 'center',
            justifyContent: 'flex-start',
            gap: '0.75em',
            marginBottom: '0.5em',
            padding: '0.75em 4em 0.75em 1em',
            border: '1px solid var(--jf-palette-divider)',
            borderRadius: '4px',
            position: 'relative'
        });

        // Image type select (disabled for existing images - must delete and re-upload to change type)
        var typeSelect = document.createElement('select');
        typeSelect.className = 'image-type-select emby-select-withcolor emby-select';
        typeSelect.setAttribute('is', 'emby-select');
        // For new uploads: flex: 1 1 140px allows it to grow when wrapped
        // For existing: fixed width to leave room for file info
        if (isExisting) {
            typeSelect.style.cssText = 'width: 140px; flex: 0 0 140px;';
            typeSelect.disabled = true;
        } else {
            typeSelect.style.cssText = 'flex: 1 1 140px; min-width: 140px;';
        }

        for (var i = 0; i < typesForDropdown.length; i++) {
            var type = typesForDropdown[i];
            var option = document.createElement('option');
            option.value = type.value;
            option.textContent = type.label;
            if (existingImage && existingImage.imageType === type.value) {
                option.selected = true;
            }
            typeSelect.appendChild(option);
        }
        row.appendChild(typeSelect);

        // File input (only for new uploads, not existing images)
        if (!isExisting) {
            // New upload - drop zone containing filename and preview
            var fileInput = document.createElement('input');
            fileInput.type = 'file';
            fileInput.className = 'image-file-input';
            fileInput.accept = 'image/jpeg,image/png,image/webp,image/gif,image/bmp,image/avif,image/tiff,image/apng,image/x-icon';
            fileInput.style.display = 'none';
            fileInput.id = 'file-input-' + rowId;
            row.appendChild(fileInput);

            // Create drop zone wrapper - wider to contain filename and preview
            var dropZone = document.createElement('div');
            dropZone.className = 'image-drop-zone';
            // flex: 10 1 250px gives it higher grow priority than select, so it takes more space when inline
            // but both will be full width when wrapped due to min-width constraints
            // Row padding handles clearance from the remove button
            dropZone.style.cssText = 'flex: 10 1 250px; border: 2px dashed var(--jf-palette-divider); border-radius: 4px; padding: 0.5em 1em; cursor: pointer; transition: all 0.2s ease; min-width: 200px;';

            // Default content (shown when no file selected)
            var dropZoneDefault = document.createElement('div');
            dropZoneDefault.className = 'drop-zone-default';
            dropZoneDefault.style.cssText = 'display: flex; align-items: center; gap: 0.5em;';

            var dropIcon = document.createElement('span');
            dropIcon.className = 'material-icons';
            dropIcon.style.cssText = 'font-size: 1.5em; color: var(--jf-palette-text-disabled);';
            dropIcon.textContent = 'upload_file';
            dropZoneDefault.appendChild(dropIcon);

            var dropText = document.createElement('span');
            dropText.style.cssText = 'font-size: 0.95em; color: var(--jf-palette-text-secondary);';
            dropText.textContent = 'Drop image here or click to browse';
            dropZoneDefault.appendChild(dropText);

            dropZone.appendChild(dropZoneDefault);

            // Selected content (shown when file is selected)
            var dropZoneSelected = document.createElement('div');
            dropZoneSelected.className = 'drop-zone-selected';
            dropZoneSelected.style.cssText = 'display: none; align-items: center; gap: 0.75em;';

            var previewContainer = document.createElement('div');
            previewContainer.className = 'image-preview-container';
            previewContainer.style.cssText = 'width: 40px; height: 40px; flex: 0 0 auto; display: flex; align-items: center; justify-content: center; border: 1px solid var(--jf-palette-divider); border-radius: 4px; overflow: hidden; background: var(--jf-palette-background-paper);';

            var placeholderIcon = document.createElement('span');
            placeholderIcon.className = 'material-icons';
            placeholderIcon.style.cssText = 'color: var(--jf-palette-text-secondary); font-size: 18px;';
            placeholderIcon.textContent = 'image';
            previewContainer.appendChild(placeholderIcon);
            dropZoneSelected.appendChild(previewContainer);

            var fileNameSpan = document.createElement('span');
            fileNameSpan.className = 'selected-file-name';
            fileNameSpan.style.cssText = 'flex: 1 1 auto; font-size: 0.95em; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; min-width: 0;';
            dropZoneSelected.appendChild(fileNameSpan);

            var checkIcon = document.createElement('span');
            checkIcon.className = 'material-icons';
            checkIcon.style.cssText = 'font-size: 1.2em; color: var(--jf-palette-success-main); flex: 0 0 auto;';
            checkIcon.textContent = 'check_circle';
            dropZoneSelected.appendChild(checkIcon);

            dropZone.appendChild(dropZoneSelected);
            row.appendChild(dropZone);

            // Get CSS variable values for styling
            var themeColors = SmartLists.getThemeColors();
            var primaryColor = themeColors.primaryColor;
            var successColor = themeColors.successColor;
            var successChannel = themeColors.successChannel;
            var primaryChannel = themeColors.primaryChannel;
            var dividerColor = themeColors.dividerColor;

            // Helper to show file selected state
            function showFileSelected(fileName) {
                dropZoneDefault.style.display = 'none';
                dropZoneSelected.style.display = 'flex';
                fileNameSpan.textContent = fileName;
                dropZone.style.borderColor = successColor;
                dropZone.style.borderStyle = 'solid';
                dropZone.style.background = 'rgb(' + successChannel + ' / 0.1)';
            }

            // Helper to reset to default state
            function resetDropZone() {
                dropZoneDefault.style.display = 'flex';
                dropZoneSelected.style.display = 'none';
                fileNameSpan.textContent = '';
                dropZone.style.borderColor = dividerColor;
                dropZone.style.borderStyle = 'dashed';
                dropZone.style.background = 'transparent';
                // Reset preview
                previewContainer.innerHTML = '';
                var icon = document.createElement('span');
                icon.className = 'material-icons';
                icon.style.cssText = 'color: var(--jf-palette-text-secondary); font-size: 18px;';
                icon.textContent = 'image';
                previewContainer.appendChild(icon);
            }

            // Click to browse
            dropZone.addEventListener('click', function () {
                fileInput.click();
            });

            // Drag and drop handlers
            dropZone.addEventListener('dragover', function (e) {
                e.preventDefault();
                e.stopPropagation();
                this.style.borderColor = primaryColor;
                this.style.borderStyle = 'solid';
                this.style.background = 'rgb(' + primaryChannel + ' / 0.1)';
            });

            dropZone.addEventListener('dragleave', function (e) {
                e.preventDefault();
                e.stopPropagation();
                // Restore state based on whether file is selected
                if (fileInput.files && fileInput.files.length > 0) {
                    this.style.borderColor = successColor;
                    this.style.borderStyle = 'solid';
                    this.style.background = 'rgb(' + successChannel + ' / 0.1)';
                } else {
                    this.style.borderColor = dividerColor;
                    this.style.borderStyle = 'dashed';
                    this.style.background = 'transparent';
                }
            });

            dropZone.addEventListener('drop', function (e) {
                e.preventDefault();
                e.stopPropagation();

                var files = e.dataTransfer.files;
                if (files && files.length > 0) {
                    var file = files[0];
                    if (file.type.startsWith('image/')) {
                        // Set file on the input
                        var dataTransfer = new DataTransfer();
                        dataTransfer.items.add(file);
                        fileInput.files = dataTransfer.files;

                        // Trigger change event to update preview
                        var event = new Event('change', { bubbles: true });
                        fileInput.dispatchEvent(event);
                    } else {
                        SmartLists.showNotification('Please drop an image file', 'warning');
                        resetDropZone();
                    }
                }
            });

            // Update drop zone when file is selected
            fileInput.addEventListener('change', function () {
                if (this.files && this.files.length > 0) {
                    var file = this.files[0];
                    // The server refuses SVG covers (an SVG can carry script). Say so now, for a dropped
                    // file as well, instead of failing after the list was saved
                    if (file.type === 'image/svg+xml' || /\.svg$/i.test(file.name)) {
                        this.value = '';
                        resetDropZone();
                        SmartLists.showNotification('SVG files cannot be used as cover images. Use a PNG, JPEG or WebP image instead.', 'warning');
                        return;
                    }
                    showFileSelected(file.name);

                    // Update preview thumbnail
                    if (file.type.startsWith('image/')) {
                        var reader = new FileReader();
                        reader.onload = function (e) {
                            previewContainer.innerHTML = '<img src="' + e.target.result + '" style="max-width: 100%; max-height: 100%; object-fit: contain;">';
                        };
                        reader.readAsDataURL(file);
                    }
                } else {
                    resetDropZone();
                }
            });
        }

        // File info container - only for existing images now
        var fileInfoDiv = document.createElement('div');
        fileInfoDiv.className = 'image-file-info';

        if (isExisting) {
            // flex: 1 fills remaining space, content is left-aligned via nested flex
            fileInfoDiv.style.cssText = 'flex: 1; display: flex; align-items: center; gap: 0.75em; min-width: 0;';

            // Preview thumbnail for existing images - added first (left side)
            var existingPreviewContainer = document.createElement('div');
            existingPreviewContainer.className = 'image-preview-container';
            existingPreviewContainer.style.cssText = 'width: 40px; height: 40px; flex: 0 0 auto; display: flex; align-items: center; justify-content: center; border: 1px solid var(--jf-palette-divider); border-radius: 4px; overflow: hidden; background: var(--jf-palette-background-paper);';

            var previewLink = document.createElement('a');
            previewLink.href = existingImage.previewUrl;
            previewLink.target = '_blank';
            previewLink.rel = 'noopener noreferrer';
            previewLink.style.cssText = 'display: flex; width: 100%; height: 100%; align-items: center; justify-content: center;';

            var previewImg = document.createElement('img');
            previewImg.src = existingImage.previewUrl;
            previewImg.style.cssText = 'max-width: 100%; max-height: 100%; object-fit: contain;';
            previewLink.appendChild(previewImg);
            existingPreviewContainer.appendChild(previewLink);
            fileInfoDiv.appendChild(existingPreviewContainer);

            // Filename link - added second (right of preview)
            var link = document.createElement('a');
            link.href = existingImage.previewUrl;
            link.target = '_blank';
            link.rel = 'noopener noreferrer';
            link.style.cssText = 'color: var(--jf-palette-primary-main); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; min-width: 0; flex: 1 1 auto;';
            link.textContent = existingImage.fileName;
            fileInfoDiv.appendChild(link);

            var hiddenInput = document.createElement('input');
            hiddenInput.type = 'hidden';
            hiddenInput.className = 'existing-image';
            hiddenInput.setAttribute('data-image-type', existingImage.imageType);
            hiddenInput.value = existingImage.fileName;
            fileInfoDiv.appendChild(hiddenInput);

            row.appendChild(fileInfoDiv);
        }

        // Remove button - absolutely positioned to right, vertically centered
        var removeBtn = document.createElement('button');
        removeBtn.type = 'button';
        removeBtn.className = 'remove-image-btn';
        removeBtn.setAttribute('data-row-id', rowId);
        removeBtn.textContent = '\u00D7'; // × symbol
        removeBtn.title = 'Remove image';
        removeBtn.style.cssText = 'padding: 0.3em 0.6em; font-size: 1.3em; border: none; background: var(--jf-palette-error-main); color: var(--jf-palette-error-contrastText); border-radius: 4px; cursor: pointer; font-weight: 500; line-height: 1; position: absolute; right: 0.75em; top: 50%; transform: translateY(-50%);';
        row.appendChild(removeBtn);

        container.appendChild(row);

        // Add change listener to type select to update other dropdowns
        if (!isExisting) {
            typeSelect.addEventListener('change', function () {
                updateImageTypeDropdowns(page);
            });
        }

        // Update dropdowns and button visibility
        updateImageTypeDropdowns(page);
    };

    /**
     * Remove an image row
     */
    SmartLists.removeImageRow = function (page, rowId) {
        var row = page.querySelector('#' + rowId);
        if (row) {
            // If it's an existing image, mark it for deletion (will be applied on Save)
            var existingInput = row.querySelector('.existing-image');
            if (existingInput) {
                var imageType = existingInput.getAttribute('data-image-type');
                if (imageType) {
                    pendingImageDeletions[imageType] = true;
                }
            }
            row.parentNode.removeChild(row);

            // Update dropdowns to show the now-available type
            updateImageTypeDropdowns(page);
        }
    };

    /**
     * Get pending images to upload
     */
    SmartLists.getPendingImageUploads = function (page) {
        var container = page.querySelector('#custom-images-container');
        if (!container) {
            return [];
        }

        var uploads = [];
        var rows = container.querySelectorAll('.image-upload-row');

        for (var i = 0; i < rows.length; i++) {
            var row = rows[i];
            var fileInput = row.querySelector('.image-file-input');
            var typeSelect = row.querySelector('.image-type-select');

            if (fileInput && fileInput.files && fileInput.files.length > 0 && typeSelect) {
                uploads.push({
                    file: fileInput.files[0],
                    imageType: typeSelect.value
                });
            }
        }

        return uploads;
    };

    /**
     * Upload images for a smart list
     */
    SmartLists.uploadImages = function (smartListId, pendingUploads) {
        if (!pendingUploads || pendingUploads.length === 0) {
            return Promise.resolve();
        }

        var apiClient = SmartLists.getApiClient ? SmartLists.getApiClient() : ApiClient;
        var baseUrl = SmartLists.IS_USER_PAGE ? 'Plugins/SmartLists/User' : 'Plugins/SmartLists';

        // Upload images sequentially to avoid file locking issues
        var promise = Promise.resolve();
        pendingUploads.forEach(function (upload) {
            promise = promise.then(function () {
                var formData = new FormData();
                formData.append('file', upload.file);
                formData.append('imageType', upload.imageType);

                var url = apiClient.getUrl(baseUrl + '/' + smartListId + '/images');

                return fetch(url, {
                    method: 'POST',
                    headers: {
                        'Authorization': 'MediaBrowser Token="' + apiClient.accessToken() + '"'
                    },
                    body: formData
                }).then(function (response) {
                    if (!response.ok) {
                        // Read the body once: chaining .catch onto .json().then() used to swallow
                        // the parsed message along with the parse error and always report the
                        // generic "status N" text.
                        return response.text().then(function (bodyText) {
                            var detail = null;
                            try {
                                detail = SmartLists.pickErrorText(JSON.parse(bodyText));
                            } catch (e) {
                                detail = null;
                            }
                            throw new Error(detail || ('Upload failed with status ' + response.status));
                        });
                    }
                    return response.json();
                });
            });
        });

        return promise;
    };

    /**
     * Load existing images for a smart list
     */
    SmartLists.loadExistingImages = function (page, smartListId) {
        if (!smartListId) {
            return Promise.resolve();
        }

        currentSmartListId = smartListId;
        var apiClient = SmartLists.getApiClient ? SmartLists.getApiClient() : ApiClient;
        var baseUrl = SmartLists.IS_USER_PAGE ? 'Plugins/SmartLists/User' : 'Plugins/SmartLists';

        return apiClient.ajax({
            type: 'GET',
            url: apiClient.getUrl(baseUrl + '/' + smartListId + '/images'),
            contentType: 'application/json'
        }).then(function (response) {
            if (!response.ok) {
                throw new Error('Failed to load images');
            }
            return response.json();
        }).then(function (images) {
            SmartLists.initCustomImagesContainer(page);

            if (images && images.length > 0) {
                // Sort images according to VALID_IMAGE_TYPES order
                var sortedImages = images.slice().sort(function(a, b) {
                    var indexA = -1;
                    var indexB = -1;
                    for (var i = 0; i < VALID_IMAGE_TYPES.length; i++) {
                        if (VALID_IMAGE_TYPES[i].value === a.ImageType) {
                            indexA = i;
                        }
                        if (VALID_IMAGE_TYPES[i].value === b.ImageType) {
                            indexB = i;
                        }
                    }
                    // Put unknown types at the end
                    if (indexA === -1) indexA = 999;
                    if (indexB === -1) indexB = 999;
                    return indexA - indexB;
                });

                for (var i = 0; i < sortedImages.length; i++) {
                    var img = sortedImages[i];
                    // Add cache-busting parameter to ensure fresh images after updates
                    var imageUrl = apiClient.getUrl(baseUrl + '/' + smartListId + '/images/' + img.ImageType + '/file');
                    imageUrl += (imageUrl.indexOf('?') === -1 ? '?' : '&') + '_t=' + Date.now();
                    SmartLists.addImageRow(page, {
                        imageType: img.ImageType,
                        fileName: img.FileName,
                        previewUrl: imageUrl
                    });
                    existingImages[img.ImageType] = img.FileName;
                }
            }
        }).catch(function (err) {
            console.error('Failed to load images:', err);
        });
    };

    /**
     * Delete an image
     */
    SmartLists.deleteImage = function (smartListId, imageType) {
        var apiClient = SmartLists.getApiClient ? SmartLists.getApiClient() : ApiClient;
        var baseUrl = SmartLists.IS_USER_PAGE ? 'Plugins/SmartLists/User' : 'Plugins/SmartLists';

        return apiClient.ajax({
            type: 'DELETE',
            url: apiClient.getUrl(baseUrl + '/' + smartListId + '/images/' + imageType),
            contentType: 'application/json'
        });
    };

    /**
     * Apply pending image deletions for a smart list
     * @param {string} smartListId The smart list ID
     * @param {Array} pendingUploads Optional array of pending uploads to check for replacement
     * @returns {Promise} Promise that resolves when all deletions are applied
     */
    SmartLists.applyImageDeletions = function (smartListId, pendingUploads) {
        var deletions = Object.keys(pendingImageDeletions);
        if (deletions.length === 0 || !smartListId) {
            return Promise.resolve();
        }

        // Filter out deletions where a new image of the same type is being uploaded
        // This handles the "replace image" scenario: user removes old Primary, adds new Primary
        if (pendingUploads && pendingUploads.length > 0) {
            var uploadTypes = {};
            for (var i = 0; i < pendingUploads.length; i++) {
                uploadTypes[pendingUploads[i].imageType] = true;
            }
            deletions = deletions.filter(function (imageType) {
                return !uploadTypes[imageType];
            });
        }

        if (deletions.length === 0) {
            // All deletions were skipped because new images of the same types are being uploaded
            pendingImageDeletions = {};
            return Promise.resolve();
        }

        var apiClient = SmartLists.getApiClient ? SmartLists.getApiClient() : ApiClient;
        var baseUrl = SmartLists.IS_USER_PAGE ? 'Plugins/SmartLists/User' : 'Plugins/SmartLists';

        // Apply deletions sequentially
        var promise = Promise.resolve();
        deletions.forEach(function (imageType) {
            var apiUrl = apiClient.getUrl(baseUrl + '/' + smartListId + '/images/' + imageType);
            promise = promise.then(function () {
                return apiClient.ajax({
                    type: 'DELETE',
                    url: apiUrl,
                    contentType: 'application/json'
                }).then(function (response) {
                    if (!response.ok) {
                        throw new Error('Failed to delete image');
                    }
                }).catch(function (err) {
                    console.error('Image deletion error:', err);
                    throw err;
                });
            });
        });

        return promise.then(function () {
            pendingImageDeletions = {};
        });
    };

    /**
     * Clear all pending images (called when form is cleared)
     */
    SmartLists.clearPendingImages = function (page) {
        SmartLists.initCustomImagesContainer(page);
    };

    /**
     * Check if there are pending image deletions
     */
    SmartLists.hasPendingImageDeletions = function () {
        return Object.keys(pendingImageDeletions).length > 0;
    };

    /**
     * Get image URL for display in manage list
     */
    SmartLists.getImageDisplayUrl = function (smartListId, imageType) {
        var apiClient = SmartLists.getApiClient ? SmartLists.getApiClient() : ApiClient;
        var baseUrl = SmartLists.IS_USER_PAGE ? 'Plugins/SmartLists/User' : 'Plugins/SmartLists';
        return apiClient.getUrl(baseUrl + '/' + smartListId + '/images/' + imageType + '/file');
    };

})(window.SmartLists = window.SmartLists || {});
