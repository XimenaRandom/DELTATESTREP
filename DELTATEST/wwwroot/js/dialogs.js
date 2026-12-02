const listeners = new WeakMap();

export function initialize(dialog, receiver) {
    const cancel = event => {
        event.preventDefault();
        receiver.invokeMethodAsync("Cancel");
    };
    let validationPending = false;
    const invalid = event => {
        event.preventDefault(); // Keep HTML validation, suppress the browser tooltip.
        if (validationPending || dialog.open) return;
        validationPending = true;
        const field = event.target;
        const label = field.labels?.[0]?.textContent.trim() || field.getAttribute("aria-label") || "este campo";
        const validity = field.validity;
        let help = "Revisa el valor ingresado.";
        if (validity.valueMissing) help = "Completa este campo obligatorio.";
        else if (validity.typeMismatch && field.type === "email") help = "Ingresa un correo electrónico válido.";
        else if (validity.rangeUnderflow) help = `El valor mínimo permitido es ${field.min}.`;
        else if (validity.rangeOverflow) help = `El valor máximo permitido es ${field.max}.`;
        else if (validity.tooLong) help = `Se permiten como máximo ${field.maxLength} caracteres.`;
        else if (validity.tooShort) help = `Ingresa al menos ${field.minLength} caracteres.`;
        else if (validity.badInput || validity.stepMismatch) help = "Ingresa un número válido dentro del rango permitido.";
        queueMicrotask(() => {
            receiver.invokeMethodAsync("ReportValidation", `${label}: ${help}`);
        });
        setTimeout(() => { validationPending = false; }, 0);
    };
    dialog.addEventListener("cancel", cancel);
    document.addEventListener("invalid", invalid, true);
    listeners.set(dialog, { cancel, invalid });
}

export function open(dialog) {
    if (!dialog.open) dialog.showModal();
    dialog.querySelector('[data-dialog-default]:not([data-dialog-default="false"])')?.focus();
}

export function close(dialog) {
    if (dialog.open) dialog.close();
}

export function dispose(dialog) {
    close(dialog);
    const handlers = listeners.get(dialog);
    if (handlers) {
        dialog.removeEventListener("cancel", handlers.cancel);
        document.removeEventListener("invalid", handlers.invalid, true);
    }
    listeners.delete(dialog);
}
