const STORAGE_KEY = "pollpulse_voter_token";

function getCookie(name) {
  const match = document.cookie.match(new RegExp("(^| )" + name + "=([^;]+)"));
  return match ? decodeURIComponent(match[2]) : null;
}

function setCookie(name, value) {
  const expires = new Date(Date.now() + 365 * 864e5).toUTCString();
  document.cookie = `${name}=${encodeURIComponent(value)}; expires=${expires}; path=/; SameSite=Lax`;
}

function computeBrowserFingerprint() {
  const raw = [
    navigator.userAgent,
    navigator.language,
    screen.width + "x" + screen.height,
    screen.colorDepth,
    Intl.DateTimeFormat().resolvedOptions().timeZone
  ].join("|");

  let hash = 2166136261;
  for (let i = 0; i < raw.length; i++) {
    hash ^= raw.charCodeAt(i);
    hash = Math.imul(hash, 16777619);
  }
  return (hash >>> 0).toString(16);
}

export function getOrCreateVoterToken() {
  let token = localStorage.getItem(STORAGE_KEY) || getCookie(STORAGE_KEY);
  if (!token) {
    const fp = computeBrowserFingerprint();
    const randomPart = crypto.randomUUID ? crypto.randomUUID() : Math.random().toString(36).slice(2);
    token = `fp_${fp}_${randomPart}`;
  }
  localStorage.setItem(STORAGE_KEY, token);
  setCookie(STORAGE_KEY, token);
  return token;
}

export function markPollVotedLocally(code) {
  localStorage.setItem(`poll_voted_${code}`, "1");
}

export function hasVotedLocally(code) {
  return localStorage.getItem(`poll_voted_${code}`) === "1";
}

export function saveCreatorSecret(code, secret) {
  localStorage.setItem(`poll_secret_${code}`, secret);
}

export function getCreatorSecret(code) {
  return localStorage.getItem(`poll_secret_${code}`) || "";
}
