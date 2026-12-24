// Keeps a <dialog> element in step with the state its component holds.
export function setOpen(dialog, open) {
    if (!dialog || dialog.open === open) return;
    if (open) dialog.showModal();
    else dialog.close();
}
