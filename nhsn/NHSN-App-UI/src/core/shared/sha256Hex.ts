const HEX_RADIX = 16;
const HEX_BYTE_LENGTH = 2;

/** The SHA-256 of the text as upper-case hex, the form the BFF records for a username. */
export async function sha256Hex(text: string): Promise<string> {
  const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(text));
  return Array.from(new Uint8Array(digest), byte => byte.toString(HEX_RADIX).padStart(HEX_BYTE_LENGTH, '0'))
    .join('')
    .toUpperCase();
}
