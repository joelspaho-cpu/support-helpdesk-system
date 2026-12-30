// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// <form data-submit-once>: ignore a second submit, e.g. a double-click on the button.
// This is only for the customer's convenience; the server must still handle a repeated request safely.
document.addEventListener('submit', event => {
    const form = event.target;
    if (event.defaultPrevented || !form.hasAttribute('data-submit-once')) return;

    if (form.dataset.submitted) event.preventDefault();
    else form.dataset.submitted = 'true';
});
// The back button can bring a page back exactly as it was left, so allow submitting again.
window.addEventListener('pageshow', () => {
    document.querySelectorAll('form[data-submitted]').forEach(form => delete form.dataset.submitted);
});
