export function showDialog(dialog) {
    if (dialog && !dialog.open) dialog.showModal();
}

export function closeDialog(dialog) {
    if (dialog && dialog.open) dialog.close();
}

export function focusById(id) {
    const element = document.getElementById(id);
    if (!element) return;
    element.focus();
    element.scrollIntoView();
}
