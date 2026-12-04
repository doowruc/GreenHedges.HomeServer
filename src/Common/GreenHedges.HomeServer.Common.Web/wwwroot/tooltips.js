// Hover text for every web app: pages only write title="…". Each layout loads this after Bootstrap's script, and
// tooltips.css with its styles (both served from Common.Web at /_content/GreenHedges.HomeServer.Common.Web/).
//   - An element with a title gets a Bootstrap tooltip instead of the browser's own. Tooltips go on <body>, so a
//     scrolling table (.table-responsive) can't clip them.
//   - Text with one is marked as having it (has-tip: a dotted underline and the help cursor), and so is an icon
//     (has-tip-icon: the help cursor). Links, buttons and form controls aren't marked: the tooltip only names them.
//   - Elements added later (a cloned form row, a table page) get theirs as they arrive.
//   - A dropdown's toggle keeps its title as it is (Bootstrap can't put a tooltip on it too).
//   - Opening a dialog hides any tooltip still showing (e.g. on the link that opened it).
(() => {
    'use strict';
    const titled = '[title], [data-bs-original-title]';
    const unmarked = 'a, button, input, select, textarea, label, summary, .btn, [role="button"]';

    function setUp(el) {
        if (el.matches('[data-bs-toggle="dropdown"], canvas, iframe') || bootstrap.Tooltip.getInstance(el)) return;
        if (el.matches('.bi')) el.classList.add('has-tip-icon');
        else if (!el.matches(unmarked)) el.classList.add('has-tip');
        new bootstrap.Tooltip(el, { container: 'body' });
    }

    function setUpWithin(root) {
        if (root.matches(titled)) setUp(root);
        root.querySelectorAll(titled).forEach(setUp);
    }

    setUpWithin(document.body);
    new MutationObserver(changes => changes.forEach(change => change.addedNodes.forEach(node => {
        if (node.nodeType === Node.ELEMENT_NODE) setUpWithin(node);
    }))).observe(document.body, { childList: true, subtree: true });

    document.addEventListener('show.bs.modal', () =>
        document.querySelectorAll('[aria-describedby^="tooltip"]').forEach(el => bootstrap.Tooltip.getInstance(el)?.hide()));
})();
