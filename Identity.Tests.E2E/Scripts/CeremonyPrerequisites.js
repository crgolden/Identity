({ tagName, submitButtonName, registerSelector, operationAttributeName }) => {
    const element = document.querySelector(tagName);
    const button = document.querySelector(`button[name="${submitButtonName}"]`);
    const prerequisites = {
        isSecureContext: window.isSecureContext,
        hasCredentials: navigator.credentials !== undefined,
        hasPublicKeyCredential: typeof PublicKeyCredential !== 'undefined',
        hasParseCreationOptions: typeof PublicKeyCredential !== 'undefined'
            && typeof PublicKeyCredential.parseCreationOptionsFromJSON === 'function',
        hasParseRequestOptions: typeof PublicKeyCredential !== 'undefined'
            && typeof PublicKeyCredential.parseRequestOptionsFromJSON === 'function',
        customElementDefined: customElements.get(tagName) !== undefined,
        elementUpgraded: element instanceof (customElements.get(tagName) ?? HTMLElement)
            && element?.internals !== undefined,
        elementSeesForm: element?.internals?.form !== null
            && element?.internals?.form !== undefined,
        operation: element?.getAttribute(operationAttributeName),
        clickTargetIsSubmitter: button?.matches(registerSelector) === true,
    };
    return Object.entries(prerequisites).filter(([, met]) => !met).map(([name]) => name);
}
