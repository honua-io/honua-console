// A number or date input reports an empty value while its text is invalid; only the browser can tell that from a cleared field.
export function fieldsToCorrect(form, nameAttribute) {
    return [...form.querySelectorAll(`[${nameAttribute}]`)]
        .filter(input => input.validity.badInput || input.validity.valueMissing)
        .map(input => input.getAttribute(nameAttribute));
}

export function isEmptied(input) {
    return input.value === '' && !input.validity.badInput;
}
