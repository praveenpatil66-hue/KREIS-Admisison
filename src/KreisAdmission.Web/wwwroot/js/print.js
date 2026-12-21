// Print button on the print pages (kept in a file: the site's security policy blocks inline scripts).
document.addEventListener('DOMContentLoaded', function () {
    document.querySelectorAll('[data-print]').forEach(function (b) {
        b.addEventListener('click', function () { window.print(); });
    });
});
