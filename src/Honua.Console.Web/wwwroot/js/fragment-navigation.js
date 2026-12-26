// In-page section navigation: Blazor's interactive router intercepts same-page
// "#id" links and resolves bare fragments against <base href="/console/">,
// changing the address to Console Home. Handle pure-fragment anchors against
// the current pathname and search string, and move focus for skip/section links.
// Capture phase so this runs before Blazor's delegated router handler.
document.addEventListener('click', function (e) {
    if (!e.target || typeof e.target.closest !== 'function') { return; }
    var anchor = e.target.closest('a[href^="#"]');
    if (!anchor) { return; }
    var id = anchor.getAttribute('href').slice(1);
    if (!id) { return; }
    var target = document.getElementById(id);
    if (!target) { return; }
    e.preventDefault();
    e.stopPropagation();
    target.scrollIntoView({ behavior: 'smooth', block: 'start' });
    if (typeof target.focus === 'function') { target.focus({ preventScroll: true }); }
    if (history.replaceState) {
        history.replaceState(null, '', window.location.pathname + window.location.search + '#' + id);
    }
}, true);
