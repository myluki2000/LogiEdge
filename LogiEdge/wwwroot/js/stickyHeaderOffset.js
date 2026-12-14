// Keeps the CSS custom property --sticky-header-h in sync with the height of an observed sticky
// page-header element (passed in as an ElementReference, which arrives here as a real HTMLElement),
// so sticky toolbars below it (e.g. the invoice editor lines-card toolbar) can pin directly
// underneath with `top: var(--sticky-header-h)`. The ResizeObserver keeps the offset correct when
// the header wraps to additional lines on narrow viewports.
// observe() returns true once observation is set up, or false when the element is not available
// yet (an unpopulated ElementReference arrives as null) so the caller can retry.
window.stickyHeaderOffset = {
    observe: function (element) {
        if (!element) {
            return false;
        }
        var root = document.documentElement;
        var apply = function () {
            root.style.setProperty('--sticky-header-h', element.offsetHeight + 'px');
        };
        if (element._stickyHeaderObserver) {
            element._stickyHeaderObserver.disconnect();
        }
        if (window.ResizeObserver) {
            element._stickyHeaderObserver = new ResizeObserver(apply);
            element._stickyHeaderObserver.observe(element);
        }
        apply();
        return true;
    },
    clear: function (element) {
        if (element && element._stickyHeaderObserver) {
            element._stickyHeaderObserver.disconnect();
            element._stickyHeaderObserver = null;
            document.documentElement.style.removeProperty('--sticky-header-h');
        }
    }
};
