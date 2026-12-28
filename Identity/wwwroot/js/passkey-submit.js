const PASSKEY_TAG_NAME = 'passkey-submit';
const PASSKEY_SUBMIT_BUTTON_NAME = '__passkeySubmit';
const PASSKEY_CREATION_OPTIONS_PATH = '/Account/PasskeyCreationOptions';
const PASSKEY_OPTIONS_METHOD = 'POST';
const PASSKEY_OPTIONS_CREDENTIALS = 'include';
const CREATE_PASSKEY_OPERATION = 'Create';
const REQUEST_PASSKEY_OPERATION = 'Request';
const CONDITIONAL_MEDIATION = 'conditional';
const AUTOFILL_DISABLED = 'off';
const ABORTED_CEREMONY = 'AbortError';
const UNSERIALIZABLE_CREDENTIAL = 'TypeError';
const REFUSED_CEREMONY = 'NotAllowedError';
const REFUSED_CEREMONY_MESSAGE = 'No passkey was provided by the authenticator.';

const browserSupportsPasskeys =
    navigator.credentials !== undefined &&
    globalThis.PublicKeyCredential !== undefined &&
    typeof globalThis.PublicKeyCredential.parseCreationOptionsFromJSON === 'function' &&
    typeof globalThis.PublicKeyCredential.parseRequestOptionsFromJSON === 'function';

async function fetchWithErrorHandling(url, options = {}) {
    const response = await fetch(url, {
        credentials: PASSKEY_OPTIONS_CREDENTIALS,
        ...options
    });
    if (!response.ok) {
        throw new Error(`The server responded with status ${response.status}.`);
    }
    return response;
}

async function createCredential(headers, signal) {
    const optionsResponse = await fetchWithErrorHandling(PASSKEY_CREATION_OPTIONS_PATH, {
        method: PASSKEY_OPTIONS_METHOD,
        headers,
        signal,
    });
    const optionsJson = await optionsResponse.json();
    const options = PublicKeyCredential.parseCreationOptionsFromJSON(optionsJson);
    return await navigator.credentials.create({ publicKey: options, signal });
}

async function requestCredential(email, mediation, headers, signal) {
    const optionsResponse = await fetchWithErrorHandling(`/Account/PasskeyRequestOptions?username=${email}`, {
        method: PASSKEY_OPTIONS_METHOD,
        headers,
        signal,
    });
    const optionsJson = await optionsResponse.json();
    const options = PublicKeyCredential.parseRequestOptionsFromJSON(optionsJson);
    return await navigator.credentials.get({ publicKey: options, mediation, signal });
}

customElements.define(PASSKEY_TAG_NAME, class extends HTMLElement {
    static formAssociated = true;

    connectedCallback() {
        this.internals = this.attachInternals();
        this.attrs = {
            operation: this.getAttribute('operation'),
            name: this.getAttribute('name'),
            emailName: this.getAttribute('email-name'),
            requestTokenName: this.getAttribute('request-token-name'),
            requestTokenValue: this.getAttribute('request-token-value'),
            autofill: this.getAttribute('autofill'),
        };

        this.internals.form.addEventListener('submit', (event) => {
            if (event.submitter?.name === PASSKEY_SUBMIT_BUTTON_NAME) {
                event.preventDefault();
                void this.obtainAndSubmitCredential();
            }
        });

        void this.tryAutofillPasskey();
    }

    disconnectedCallback() {
        this.abortController?.abort();
    }

    async obtainCredential(useConditionalMediation, signal) {
        if (!browserSupportsPasskeys) {
            throw new Error('Some passkey features are missing. Please update your browser.');
        }

        const headers = {
            [this.attrs.requestTokenName]: this.attrs.requestTokenValue,
        };

        if (this.attrs.operation === CREATE_PASSKEY_OPERATION) {
            return await createCredential(headers, signal);
        } else if (this.attrs.operation === REQUEST_PASSKEY_OPERATION) {
            const email = new FormData(this.internals.form).get(this.attrs.emailName);
            const mediation = useConditionalMediation ? CONDITIONAL_MEDIATION : undefined;
            return await requestCredential(email, mediation, headers, signal);
        } else {
            throw new Error(`Unknown passkey operation '${this.attrs.operation}'.`);
        }
    }

    async obtainAndSubmitCredential(useConditionalMediation = false) {
        this.abortController?.abort();
        this.abortController = new AbortController();
        const signal = this.abortController.signal;
        const formData = new FormData();
        try {
            const credential = await this.obtainCredential(useConditionalMediation, signal);
            let credentialJson;
            try {
                credentialJson = this.toBase64UrlAlphabet(JSON.stringify(credential));
                credentialJson = this.withClientExtensionResults(credentialJson);
            } catch (error) {
                if (error.name !== UNSERIALIZABLE_CREDENTIAL) {
                    throw error;
                }

                credentialJson = JSON.stringify({
                    authenticatorAttachment: credential.authenticatorAttachment,
                    clientExtensionResults: credential.getClientExtensionResults(),
                    id: credential.id,
                    rawId: this.convertToBase64(credential.rawId),
                    response: {
                        attestationObject: this.convertToBase64(credential.response.attestationObject),
                        authenticatorData: this.convertToBase64(credential.response.authenticatorData ?? credential.response.getAuthenticatorData?.() ?? undefined),
                        clientDataJSON: this.convertToBase64(credential.response.clientDataJSON),
                        publicKey: this.convertToBase64(credential.response.getPublicKey?.() ?? undefined),
                        publicKeyAlgorithm: credential.response.getPublicKeyAlgorithm?.() ?? undefined,
                        transports: credential.response.getTransports?.() ?? undefined,
                        signature: this.convertToBase64(credential.response.signature),
                        userHandle: this.convertToBase64(credential.response.userHandle),
                    },
                    type: credential.type,
                });
            }
            formData.append(`${this.attrs.name}.CredentialJson`, credentialJson);
        } catch (error) {
            if (error.name === ABORTED_CEREMONY) {
                return;
            }
            if (useConditionalMediation) {
                return;
            }
            const errorMessage = error.name === REFUSED_CEREMONY
                ? REFUSED_CEREMONY_MESSAGE
                : error.message;
            formData.append(`${this.attrs.name}.Error`, errorMessage);
        }
        this.internals.setFormValue(formData);
        this.internals.form.submit();
    }

    toBase64UrlAlphabet(value) {
        return value.replaceAll('+', '-').replaceAll('/', '_');
    }

    stripBase64Padding(value) {
        return value.split('=')[0];
    }

    withClientExtensionResults(credentialJson) {
        const parsed = JSON.parse(credentialJson);
        if (parsed.clientExtensionResults) {
            return credentialJson;
        }
        parsed.clientExtensionResults = {};
        return JSON.stringify(parsed);
    }

    convertToBase64(o) {
        if (!o) {
            return undefined;
        }

        if (Array.isArray(o)) {
            o = Uint8Array.from(o);
        }

        if (o instanceof ArrayBuffer) {
            o = new Uint8Array(o);
        }

        if (o instanceof Uint8Array) {
            o = globalThis.btoa(Array.from(o, (byte) => String.fromCodePoint(byte)).join(''));
        }

        if (typeof o !== 'string') {
            throw new TypeError('Could not convert to base64 string');
        }

        return this.stripBase64Padding(this.toBase64UrlAlphabet(o));
    }

    async tryAutofillPasskey() {
        if (this.attrs.autofill === AUTOFILL_DISABLED) {
            return;
        }

        if (browserSupportsPasskeys && this.attrs.operation === REQUEST_PASSKEY_OPERATION && await PublicKeyCredential.isConditionalMediationAvailable?.()) {
            const useConditionalMediation = true;
            await this.obtainAndSubmitCredential(useConditionalMediation);
        }
    }
});