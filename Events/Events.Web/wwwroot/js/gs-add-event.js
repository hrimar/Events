// Organizer "Add event" form (GS-REQ-011, 11.2, 11.3): subcategories of the chosen category, "time not known",
// "venue not in the list", the image picker (button, drag & drop, preview) and the browser checks of the image and
// the consent box. The server repeats every check.
(function () {
    'use strict';

    var form = document.getElementById('addEventForm');
    if (!form) {
        return;
    }

    var MAX_IMAGE_BYTES = 10 * 1024 * 1024;
    var MIN_IMAGE_WIDTH = 800;
    var MIN_IMAGE_HEIGHT = 450;
    var IMAGE_TYPES = ['image/jpeg', 'image/png', 'image/webp'];

    // Subcategories: only those of the chosen category are offered (Safari ignores "hidden" on <option>, so the list
    // is rebuilt).
    var category = document.getElementById('addEventCategory');
    var subCategory = document.getElementById('addEventSubCategory');
    var placeholder = subCategory.options[0];
    var subCategoryOptions = Array.prototype.slice.call(subCategory.querySelectorAll('option[data-category-id]'));

    function filterSubCategories() {
        var selectedValue = subCategory.value;
        subCategory.innerHTML = '';
        subCategory.appendChild(placeholder);
        subCategoryOptions.forEach(function (option) {
            if (option.getAttribute('data-category-id') === category.value) {
                subCategory.appendChild(option);
            }
        });
        subCategory.value = selectedValue;
        if (subCategory.value !== selectedValue) {
            subCategory.value = '';
        }
    }

    category.addEventListener('change', filterSubCategories);
    filterSubCategories();

    // "The time is not known yet" switches the time field off (a disabled field is not sent).
    var startTime = document.getElementById('addEventStartTime');
    var timeUnknown = document.getElementById('addEventTimeUnknown');

    function toggleTime() {
        startTime.disabled = timeUnknown.checked;
    }

    timeUnknown.addEventListener('change', toggleTime);
    toggleTime();

    // The end date cannot be before the start date.
    var startDate = document.getElementById('addEventStartDate');
    var endDate = document.getElementById('addEventEndDate');

    startDate.addEventListener('change', function () {
        endDate.min = startDate.value || endDate.min;
    });

    // "Other venue" check box: clears and disables the venue list (a disabled field is neither validated nor sent)
    // and shows the "Name and address" field.
    var venue = document.getElementById('addEventVenue');
    var otherVenue = document.getElementById('addEventOtherVenue');
    var venueTextGroup = document.getElementById('addEventVenueTextGroup');

    otherVenue.addEventListener('change', function () {
        if (otherVenue.checked) {
            // Also hides a "choose a venue" message shown before.
            venue.value = '';
            venue.classList.remove('input-validation-error');
            var venueMessage = document.querySelector('[data-valmsg-for="' + venue.name + '"]');
            if (venueMessage) {
                venueMessage.textContent = '';
            }
        }
        venue.disabled = otherVenue.checked;
        venueTextGroup.hidden = !otherVenue.checked;
    });

    // Image: button or drag & drop, checked here before sending, preview of the chosen file.
    var imageInput = document.getElementById('addEventImage');
    var storedImage = document.getElementById('addEventStoredImage');
    var dropZone = document.getElementById('addEventDropZone');
    var preview = document.getElementById('addEventImagePreview');
    var imageName = document.getElementById('addEventImageName');
    var imageError = document.getElementById('addEventImageError');

    function showImageError(message) {
        imageError.textContent = message || '';
    }

    function clearChosenFile() {
        imageInput.value = '';
        imageName.textContent = '';
        if (!storedImage.value) {
            preview.hidden = true;
            preview.removeAttribute('src');
        } else {
            preview.src = storedImage.value;
        }
    }

    function checkFile(file) {
        showImageError('');

        if (IMAGE_TYPES.indexOf(file.type) < 0) {
            showImageError(imageInput.getAttribute('data-msg-type'));
            clearChosenFile();
            return;
        }

        if (file.size > MAX_IMAGE_BYTES) {
            showImageError(imageInput.getAttribute('data-msg-too-large'));
            clearChosenFile();
            return;
        }

        var url = URL.createObjectURL(file);
        var probe = new Image();
        probe.onload = function () {
            if (probe.naturalWidth < MIN_IMAGE_WIDTH || probe.naturalHeight < MIN_IMAGE_HEIGHT) {
                URL.revokeObjectURL(url);
                showImageError(imageInput.getAttribute('data-msg-too-small'));
                clearChosenFile();
                return;
            }

            preview.src = url;
            preview.hidden = false;
            imageName.textContent = file.name;
        };
        probe.onerror = function () {
            URL.revokeObjectURL(url);
            showImageError(imageInput.getAttribute('data-msg-type'));
            clearChosenFile();
        };
        probe.src = url;
    }

    document.getElementById('addEventChooseImage').addEventListener('click', function () {
        imageInput.click();
    });

    imageInput.addEventListener('change', function () {
        if (imageInput.files && imageInput.files.length > 0) {
            checkFile(imageInput.files[0]);
        }
    });

    ['dragenter', 'dragover'].forEach(function (eventName) {
        dropZone.addEventListener(eventName, function (e) {
            e.preventDefault();
            dropZone.classList.add('is-dragover');
        });
    });

    ['dragleave', 'drop'].forEach(function (eventName) {
        dropZone.addEventListener(eventName, function (e) {
            e.preventDefault();
            dropZone.classList.remove('is-dragover');
        });
    });

    dropZone.addEventListener('drop', function (e) {
        if (e.dataTransfer && e.dataTransfer.files.length > 0) {
            imageInput.files = e.dataTransfer.files;
            checkFile(imageInput.files[0]);
        }
    });

    // On sending: an image and the consent box are required; shown together with the other field errors.
    var consent = document.getElementById('addEventConsent');
    var consentError = form.querySelector('[data-valmsg-for="Form.Consent"]');

    form.addEventListener('submit', function (e) {
        var hasImage = (imageInput.files && imageInput.files.length > 0) || !!storedImage.value;
        var ok = true;

        if (!hasImage) {
            showImageError(imageInput.getAttribute('data-msg-required'));
            ok = false;
        }

        if (!consent.checked) {
            consentError.textContent = consent.getAttribute('data-msg-consent');
            ok = false;
        } else {
            consentError.textContent = '';
        }

        if (!ok) {
            e.preventDefault();
        }
    });
})();
