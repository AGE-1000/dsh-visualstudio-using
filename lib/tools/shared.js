export function text(value) { return [{ type: 'text', text: value }]; }
export function optString(description) { return { type: 'string', description: description }; }
export function optNumber(description) { return { type: 'number', description: description }; }
export function optBoolean(description) { return { type: 'boolean', description: description }; }
export function optStringArray(description) { return { type: 'array', items: { type: 'string' }, description: description }; }

export const anyObject = { type: 'object', additionalProperties: true, properties: {} };
