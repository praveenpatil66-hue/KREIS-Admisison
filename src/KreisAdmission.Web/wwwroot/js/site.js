// Asks before one-click actions such as "Did not report" (inline scripts are blocked by the security policy).
document.addEventListener('click', function (e) {
    var b = e.target.closest('[data-confirm]');
    if (b && !window.confirm(b.getAttribute('data-confirm'))) e.preventDefault();
});
