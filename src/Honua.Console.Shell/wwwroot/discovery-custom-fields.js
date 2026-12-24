// A number or date input reports an empty value while its text is invalid; only the browser can tell that from a cleared field.
export function fieldsWithInvalidText(form) {
    return [...form.querySelectorAll('[data-discovery-custom]')]
        .filter(input => input.validity.badInput)
        .map(input => input.dataset.discoveryCustom);
}
