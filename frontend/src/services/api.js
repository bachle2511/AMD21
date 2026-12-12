const API_BASE = import.meta.env.VITE_API_BASE_URL || "/api";

async function request(path, options = {}) {
  const response = await fetch(`${API_BASE}${path}`, {
    headers: {
      "Content-Type": "application/json",
      ...(options.headers || {})
    },
    ...options
  });

  if (!response.ok) {
    let errMessage = `Request failed (${response.status})`;
    try {
      const errJson = await response.json();
      if (errJson?.error) errMessage = errJson.error;
    } catch {
      // ignore parse failure
    }
    const error = new Error(errMessage);
    error.status = response.status;
    throw error;
  }

  return response.json();
}

// File uploads send multipart/form-data, so they cannot reuse the JSON request() helper:
// the browser must set the Content-Type header (with its boundary) itself.
async function uploadFile(path, file) {
  const formData = new FormData();
  formData.append("file", file);

  const response = await fetch(`${API_BASE}${path}`, { method: "POST", body: formData });
  if (!response.ok) {
    let errMessage = `Upload failed (${response.status})`;
    if (response.status === 413) errMessage = "Image is too large (max 1 MB).";
    if (response.status === 429) errMessage = "Too many uploads. Please wait a minute and try again.";
    try {
      const errJson = await response.json();
      if (errJson?.error) errMessage = errJson.error;
    } catch {
      // ignore parse failure
    }
    const error = new Error(errMessage);
    error.status = response.status;
    throw error;
  }

  return response.json();
}

export const pollApi = {
  uploadImage: (file) => uploadFile("/polls/images", file),

  createPoll: (payload) =>
    request("/polls", { method: "POST", body: JSON.stringify(payload) }),

  getPoll: (code) => request(`/polls/${code}`),

  submitVote: (code, payload) =>
    request(`/polls/${code}/vote`, { method: "POST", body: JSON.stringify(payload) }),

  getResults: (code) => request(`/polls/${code}/results`),

  closePoll: (code, creatorSecret) =>
    request(`/polls/${code}/close`, {
      method: "POST",
      body: JSON.stringify({ creatorSecret })
    }),

  addQa: (code, content) =>
    request(`/polls/${code}/qa`, {
      method: "POST",
      body: JSON.stringify({ content })
    }),

  upvoteQa: (code, questionId) =>
    request(`/polls/${code}/qa/${questionId}/upvote`, { method: "POST" }),

  togglePinQa: (code, questionId, creatorSecret) =>
    request(`/polls/${code}/qa/${questionId}/pin`, {
      method: "POST",
      body: JSON.stringify({ creatorSecret })
    })
};

export function getHubUrl() {
  const hubBase = import.meta.env.VITE_HUB_BASE_URL || "";
  return `${hubBase}/hubs/poll`;
}
