// v0.7.1
function waitForBrowserPaint() {
    // The second frame runs after the preceding frame has been painted.
    return new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
}

function openModalById(id, editor) {
    const element = document.getElementById(id);
    if (!element) return;
    if (editor) {
        // Bootstrap's hide event covers Escape and backdrop clicks as well.
        element.editor = editor;
        if (!element.guardInstalled) {
            element.guardInstalled = true;
            // Do not let the same Escape also dismiss the new decision dialog.
            element.addEventListener("keydown", event => {
                if (event.key === "Escape" && element.editor) event.preventDefault();
            });
            element.addEventListener("hide.bs.modal", event => {
                if (!element.editor) return;
                event.preventDefault();
                element.editor.invokeMethodAsync("CancelPicker");
            });
        }
    }
    bootstrap.Modal.getOrCreateInstance(element, { focus: !editor }).show();
    if (editor) element.focus();
}

function closeModalById(id) {
    const element = document.getElementById(id);
    if (!element) return;
    element.editor = null;
    bootstrap.Modal.getInstance(element)?.hide();
}

function closeEditorModals() {
    document.querySelectorAll(".modal.show").forEach(element => closeModalById(element.id));
}

function showDraftDecision(dialog) {
    const stay = () => dialog.querySelector("[autofocus]").click();
    dialog.oncancel = event => { event.preventDefault(); stay(); };
    dialog.onclick = event => { if (event.target === dialog) stay(); };
    dialog.showModal();
}

function closeDraftDecision(dialog) {
    dialog.close();
}

function createPdfBlobUrl(base64) {
    const byteCharacters = atob(base64);
    const byteNumbers = new Array(byteCharacters.length);
    for (let i = 0; i < byteCharacters.length; i++) {
        byteNumbers[i] = byteCharacters.charCodeAt(i);
    }

    const byteArray = new Uint8Array(byteNumbers);
    const blob = new Blob([byteArray], { type: 'application/pdf' });

    return URL.createObjectURL(blob);
}

function showToast(id) {
    const toastEle = document.getElementById(id);
    if (!toastEle) {
        return;
    }
    const toastBootstrap = bootstrap.Toast.getOrCreateInstance(toastEle);
    toastBootstrap.show();
}

async function downloadFileFromStream(fileName, contentStreamReference, mimeType = 'application/octet-stream') {
    const arrayBuffer = await contentStreamReference.arrayBuffer();
    const blob = new Blob([arrayBuffer], { type: mimeType });
    const url = URL.createObjectURL(blob);
    const anchorElement = document.createElement('a');
    anchorElement.href = url;
    anchorElement.download = fileName ?? '';
    anchorElement.click();
    anchorElement.remove();
    URL.revokeObjectURL(url);
}

function enableTooltips(elementId) {
    const container = document.getElementById(elementId);
    if (!container) {
        return;
    }

    const oldTooltips = container.querySelectorAll('[data-bs-toggle="tooltip"]');
    oldTooltips.forEach(el => {
        const tooltipInstance = bootstrap.Tooltip.getInstance(el);
        if (tooltipInstance) {
            tooltipInstance.dispose();
        }
    });

    const tooltipTriggerList = container.querySelectorAll('[data-bs-toggle="tooltip"]');
    const tooltipList = [...tooltipTriggerList].map(tooltipTriggerEl =>
        new bootstrap.Tooltip(tooltipTriggerEl)
    );
}

function disableTooltips(elementId) {
    const container = document.getElementById(elementId);
    if (!container) {
        return;
    }

    const tooltipTriggerList = container.querySelectorAll('[data-bs-toggle="tooltip"]');
    const tooltipList = [...tooltipTriggerList].map(tooltipTriggerEl =>
        new bootstrap.Tooltip(tooltipTriggerEl)
    );
    tooltipList.forEach(tooltip => {
        tooltip.dispose();
    });
    cleanupOrphanedTooltips();
}

function cleanupOrphanedTooltips() {
    document.querySelectorAll('.tooltip').forEach(tooltip => {
        if (!document.body.contains(tooltip.relatedTarget) && !tooltip.getAttribute('data-bs-popper')) {
            tooltip.remove();
        }
    });

    document.querySelectorAll('[data-bs-toggle="tooltip"]').forEach(el => {
        const instance = bootstrap.Tooltip.getInstance(el);
        if (instance && !document.body.contains(el)) {
            instance.dispose();
        }
    });
}

function scrollToElement(elementId) {
    const element = document.getElementById(elementId);
    if (element) {
        element.scrollIntoView({ behavior: 'smooth', block: 'center' });
    }
}

function scrollToFirstError() {
    // Find first element with validation error (Bootstrap + Blazor)
    const error = document.querySelector(".validation-message, .invalid-feedback");

    if (error) {
        error.scrollIntoView({
            behavior: "smooth",
            block: "center"
        });
    }
}

function closeNavbar() {
    const navbar = document.getElementById("navbarOffcanvasLg");
    if (!navbar) {
        return;
    }
    const offcanvas = bootstrap.Offcanvas.getInstance(navbar)
        || new bootstrap.Offcanvas(navbar);
    if (!offcanvas) {
        return;
    }
    offcanvas.hide();
}
