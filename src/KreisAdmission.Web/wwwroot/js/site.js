// Asks before one-click actions such as "Did not report" (inline scripts are blocked by the security policy).
document.addEventListener('click', function (e) {
    var b = e.target.closest('[data-confirm]');
    if (b && !window.confirm(b.getAttribute('data-confirm'))) e.preventDefault();
});

// Date boxes (dd-mm-yyyy): put in the dashes while the user types digits, so phones need only the number pad.
document.addEventListener('input', function (e) {
    var el = e.target;
    if (!el.matches || !el.matches('input[data-date]') || (e.inputType || '').indexOf('delete') === 0) return;
    var d = el.value.replace(/\D/g, '').slice(0, 8);
    el.value = d.length > 4 ? d.slice(0, 2) + '-' + d.slice(2, 4) + '-' + d.slice(4)
        : d.length > 2 ? d.slice(0, 2) + '-' + d.slice(2) : d;
});

// Officers' dashboards refresh themselves (data-refresh="seconds"), but not while the tab is hidden.
(function () {
    var el = document.querySelector('[data-refresh]');
    if (!el) return;
    var wait = parseInt(el.getAttribute('data-refresh'), 10) * 1000, due = Date.now() + wait;
    setInterval(function () {
        if (Date.now() >= due && document.visibilityState === 'visible') window.location.reload();
    }, 5000);
})();
