import React, { useState } from "react";
import { useNavigate } from "react-router-dom";
import { Plus, Trash2, Clock, MessageSquare, Sparkles, Copy, Check, ArrowRight, ImagePlus } from "lucide-react";
import { pollApi } from "../services/api";
import { saveCreatorSecret } from "../utils/voterIdentity";

const QUESTION_TYPES = [
  { value: "MultipleChoice", label: "Multiple Choice (up to 6 options)" },
  { value: "YesNo", label: "Yes / No" },
  { value: "Rating", label: "Rating Scale (1–5 Stars)" },
  { value: "OpenText", label: "Open Text Answer" }
];

// The backend does not store Q&A yet (results always return allowQa: false),
// so the option is shown but disabled instead of promising a missing feature.
const QA_AVAILABLE = false;

const EXPIRY_PRESETS = [
  { value: "", label: "Never (Manual Close)" },
  { value: "15", label: "15 Minutes" },
  { value: "60", label: "1 Hour" },
  { value: "1440", label: "24 Hours" },
  { value: "10080", label: "7 Days" }
];

// Same limits as the API (UploadedImage.MaxBytes and ImageSignature).
const MAX_IMAGE_BYTES = 1024 * 1024;
const ACCEPTED_IMAGE_TYPES = ["image/png", "image/jpeg", "image/webp"];

// Lets the creator pick an image file for one answer. The file is uploaded right away and
// the returned url (/api/polls/images/{id}) is what the poll stores for that answer.
function ImagePicker({ label, value, onChange, onUploadingChange }) {
  const [uploading, setUploading] = useState(false);
  const [uploadError, setUploadError] = useState("");

  const handleFile = async (e) => {
    const file = e.target.files?.[0];
    e.target.value = "";
    if (!file) return;

    if (!ACCEPTED_IMAGE_TYPES.includes(file.type)) {
      setUploadError("Only PNG, JPEG or WebP images.");
      return;
    }
    if (file.size > MAX_IMAGE_BYTES) {
      setUploadError("Image must be 1 MB or smaller.");
      return;
    }

    setUploadError("");
    setUploading(true);
    onUploadingChange(1);
    try {
      const uploaded = await pollApi.uploadImage(file);
      onChange(uploaded.url);
    } catch (err) {
      setUploadError(err.message || "Could not upload the image.");
    } finally {
      setUploading(false);
      onUploadingChange(-1);
    }
  };

  return (
    <div className="flex flex-wrap items-center gap-3">
      {value ? (
        <img
          src={value}
          alt=""
          className="w-12 h-12 object-cover rounded-lg border border-slate-200"
        />
      ) : (
        <div className="w-12 h-12 rounded-lg border border-dashed border-slate-300 flex items-center justify-center text-slate-400">
          <ImagePlus className="w-5 h-5" />
        </div>
      )}
      <label className="text-xs font-semibold text-indigo-600 hover:text-indigo-700 cursor-pointer">
        {uploading ? "Uploading..." : value ? "Change image" : `Add image${label ? ` for "${label}"` : ""} (optional)`}
        <input
          type="file"
          accept={ACCEPTED_IMAGE_TYPES.join(",")}
          className="hidden"
          disabled={uploading}
          onChange={handleFile}
        />
      </label>
      {value && !uploading && (
        <button
          type="button"
          onClick={() => onChange("")}
          className="text-xs text-slate-500 hover:text-rose-600"
        >
          Remove
        </button>
      )}
      {uploadError && <span className="text-xs text-rose-600">{uploadError}</span>}
    </div>
  );
}

export default function CreatePollPage() {
  const navigate = useNavigate();
  const [question, setQuestion] = useState("");
  const [questionType, setQuestionType] = useState("MultipleChoice");
  const [options, setOptions] = useState(["", ""]);
  // Optional https image link per answer, kept in the same order as the answers.
  const [optionImages, setOptionImages] = useState(["", ""]);
  const [yesNoImages, setYesNoImages] = useState(["", ""]);
  // Number of image uploads still running; the poll cannot be created until they finish.
  const [pendingUploads, setPendingUploads] = useState(0);
  const handleUploadingChange = (delta) => setPendingUploads((count) => count + delta);
  const [expiresInMinutes, setExpiresInMinutes] = useState("");
  const [allowQa, setAllowQa] = useState(QA_AVAILABLE);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState("");
  const [createdPoll, setCreatedPoll] = useState(null);
  const [copied, setCopied] = useState(false);

  const handleOptionChange = (idx, value) => {
    setOptions((prev) => prev.map((opt, i) => (i === idx ? value : opt)));
  };

  const handleOptionImageChange = (idx, value) => {
    setOptionImages((prev) => prev.map((url, i) => (i === idx ? value : url)));
  };

  const handleYesNoImageChange = (idx, value) => {
    setYesNoImages((prev) => prev.map((url, i) => (i === idx ? value : url)));
  };

  const addOption = () => {
    if (options.length < 6) {
      setOptions((prev) => [...prev, ""]);
      setOptionImages((prev) => [...prev, ""]);
    }
  };

  const removeOption = (idx) => {
    if (options.length > 2) {
      setOptions((prev) => prev.filter((_, i) => i !== idx));
      setOptionImages((prev) => prev.filter((_, i) => i !== idx));
    }
  };

  // Send image links only when at least one is filled in; empty boxes become null.
  const buildOptionImages = () => {
    const images =
      questionType === "MultipleChoice" ? optionImages : questionType === "YesNo" ? yesNoImages : [];
    const cleaned = images.map((url) => url.trim() || null);
    return cleaned.some(Boolean) ? cleaned : undefined;
  };

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError("");
    setSubmitting(true);

    try {
      const payload = {
        question,
        questionType,
        options: questionType === "MultipleChoice" ? options : undefined,
        optionImages: buildOptionImages(),
        expiresInMinutes: expiresInMinutes ? Number(expiresInMinutes) : null,
        allowQa
      };

      const created = await pollApi.createPoll(payload);
      saveCreatorSecret(created.code, created.creatorSecret);
      setCreatedPoll(created);
    } catch (err) {
      setError(err.message || "Failed to create poll.");
    } finally {
      setSubmitting(false);
    }
  };

  if (createdPoll) {
    const shareUrl = `${window.location.origin}/poll/${createdPoll.code}`;
    const copyLink = async () => {
      await navigator.clipboard.writeText(shareUrl);
      setCopied(true);
      setTimeout(() => setCopied(false), 2000);
    };

    return (
      <div className="max-w-xl mx-auto bg-white rounded-2xl shadow-sm border border-slate-200 p-8">
        <div className="inline-flex items-center gap-2 px-3 py-1 rounded-full bg-emerald-50 text-emerald-700 text-xs font-semibold mb-4">
          <Sparkles className="w-4 h-4" />
          Poll Created Successfully
        </div>
        <h1 className="text-2xl font-bold text-slate-900 mb-2">{createdPoll.question}</h1>
        <p className="text-sm text-slate-600 mb-6">
          Share this short link with respondents. Your creator token has been saved in this browser so you can close the poll or pin Q&A items anytime.
        </p>

        <div className="flex items-center gap-2 bg-slate-50 border border-slate-200 rounded-xl p-3 mb-6">
          <input
            type="text"
            readOnly
            value={shareUrl}
            className="flex-1 bg-transparent text-sm font-mono text-slate-800 outline-none"
          />
          <button
            onClick={copyLink}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-indigo-600 text-white text-xs font-semibold hover:bg-indigo-700 transition"
          >
            {copied ? <Check className="w-4 h-4" /> : <Copy className="w-4 h-4" />}
            {copied ? "Copied" : "Copy Link"}
          </button>
        </div>

        <div className="flex flex-wrap gap-3">
          <button
            onClick={() => navigate(`/poll/${createdPoll.code}`)}
            className="flex-1 inline-flex items-center justify-center gap-2 px-4 py-2.5 rounded-xl bg-indigo-600 text-white font-semibold hover:bg-indigo-700 transition"
          >
            Open Voting Page
            <ArrowRight className="w-4 h-4" />
          </button>
          <button
            onClick={() => navigate(`/poll/${createdPoll.code}/results`)}
            className="flex-1 inline-flex items-center justify-center gap-2 px-4 py-2.5 rounded-xl border border-slate-300 text-slate-700 font-semibold hover:bg-slate-50 transition"
          >
            Watch Live Results
          </button>
        </div>
      </div>
    );
  }

  return (
    <div className="max-w-2xl mx-auto">
      <div className="mb-6">
        <h1 className="text-3xl font-extrabold text-slate-900 tracking-tight">
          Create a Live Poll in Seconds
        </h1>
        <p className="text-slate-600 mt-1">
          Collect instant responses with real-time SignalR charts, expiry timers and analytics.
        </p>
      </div>

      <form
        onSubmit={handleSubmit}
        className="bg-white rounded-2xl shadow-sm border border-slate-200 p-6 sm:p-8 space-y-6"
      >
        {error && (
          <div className="p-3.5 rounded-xl bg-rose-50 border border-rose-200 text-rose-700 text-sm font-medium">
            {error}
          </div>
        )}

        <div>
          <label className="block text-sm font-semibold text-slate-800 mb-2">
            Question Type
          </label>
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
            {QUESTION_TYPES.map((qt) => (
              <button
                type="button"
                key={qt.value}
                onClick={() => setQuestionType(qt.value)}
                className={`text-left px-3.5 py-2.5 rounded-xl border text-sm font-medium transition ${
                  questionType === qt.value
                    ? "border-indigo-600 bg-indigo-50/70 text-indigo-700"
                    : "border-slate-200 hover:border-slate-300 text-slate-700"
                }`}
              >
                {qt.label}
              </button>
            ))}
          </div>
        </div>

        <div>
          <label className="block text-sm font-semibold text-slate-800 mb-2">
            Your Question
          </label>
          <input
            type="text"
            required
            maxLength={300}
            placeholder="e.g., Which architecture pattern fits our next project best?"
            value={question}
            onChange={(e) => setQuestion(e.target.value)}
            className="w-full px-4 py-3 rounded-xl border border-slate-300 focus:border-indigo-600 focus:ring-2 focus:ring-indigo-100 outline-none text-slate-900"
          />
        </div>

        {questionType === "MultipleChoice" && (
          <div>
            <div className="flex items-center justify-between mb-2">
              <label className="text-sm font-semibold text-slate-800">
                Answer Options ({options.length}/6)
              </label>
            </div>
            <div className="space-y-2.5">
              {options.map((opt, idx) => (
                <div key={idx} className="space-y-1.5">
                  <div className="flex items-center gap-2">
                    <input
                      type="text"
                      required
                      maxLength={100}
                      placeholder={`Option ${idx + 1}`}
                      value={opt}
                      onChange={(e) => handleOptionChange(idx, e.target.value)}
                      className="flex-1 px-3.5 py-2.5 rounded-xl border border-slate-300 focus:border-indigo-600 focus:ring-2 focus:ring-indigo-100 outline-none text-sm"
                    />
                    {options.length > 2 && (
                      <button
                        type="button"
                        onClick={() => removeOption(idx)}
                        className="p-2.5 text-slate-400 hover:text-rose-600 rounded-xl hover:bg-rose-50 transition"
                        title="Remove option"
                      >
                        <Trash2 className="w-4 h-4" />
                      </button>
                    )}
                  </div>
                  <ImagePicker
                    value={optionImages[idx] || ""}
                    onChange={(url) => handleOptionImageChange(idx, url)}
                    onUploadingChange={handleUploadingChange}
                  />
                </div>
              ))}
            </div>
            {options.length < 6 && (
              <button
                type="button"
                onClick={addOption}
                className="mt-3 inline-flex items-center gap-1.5 text-sm font-semibold text-indigo-600 hover:text-indigo-700"
              >
                <Plus className="w-4 h-4" />
                Add another option
              </button>
            )}
          </div>
        )}

        {questionType === "YesNo" && (
          <div>
            <label className="block text-sm font-semibold text-slate-800 mb-2">
              Answer Images (optional)
            </label>
            <div className="space-y-2">
              {["Yes", "No"].map((label, idx) => (
                <ImagePicker
                  key={label}
                  label={label}
                  value={yesNoImages[idx]}
                  onChange={(url) => handleYesNoImageChange(idx, url)}
                  onUploadingChange={handleUploadingChange}
                />
              ))}
            </div>
          </div>
        )}

        <div className="grid grid-cols-1 sm:grid-cols-2 gap-4 pt-2 border-t border-slate-100">
          <div>
            <label className="flex items-center gap-1.5 text-sm font-semibold text-slate-800 mb-2">
              <Clock className="w-4 h-4 text-slate-500" />
              Auto-Close Expiry
            </label>
            <select
              value={expiresInMinutes}
              onChange={(e) => setExpiresInMinutes(e.target.value)}
              className="w-full px-3.5 py-2.5 rounded-xl border border-slate-300 bg-white text-sm outline-none focus:border-indigo-600"
            >
              {EXPIRY_PRESETS.map((p) => (
                <option key={p.value} value={p.value}>
                  {p.label}
                </option>
              ))}
            </select>
          </div>

          <div className="flex flex-col justify-end">
            <label
              className={`flex items-center gap-3 p-2.5 rounded-xl border border-slate-200 ${
                QA_AVAILABLE ? "cursor-pointer hover:bg-slate-50" : "cursor-not-allowed opacity-60"
              }`}
              title={QA_AVAILABLE ? undefined : "Live Q&A is not enabled on the server yet"}
            >
              <input
                type="checkbox"
                checked={allowQa}
                disabled={!QA_AVAILABLE}
                onChange={(e) => setAllowQa(e.target.checked)}
                className="w-4 h-4 text-indigo-600 rounded"
              />
              <span className="flex items-center gap-1.5 text-sm font-medium text-slate-800">
                <MessageSquare className="w-4 h-4 text-indigo-600" />
                Enable Anonymous Live Q&A
                {!QA_AVAILABLE && <span className="text-xs font-normal text-slate-500">(coming soon)</span>}
              </span>
            </label>
          </div>
        </div>

        <button
          type="submit"
          disabled={submitting || pendingUploads > 0}
          className="w-full py-3.5 px-6 rounded-xl bg-indigo-600 hover:bg-indigo-700 disabled:opacity-60 text-white font-semibold shadow-sm transition"
        >
          {submitting
            ? "Creating Poll..."
            : pendingUploads > 0
              ? "Uploading images..."
              : "Create Poll & Generate Short Link"}
        </button>
      </form>
    </div>
  );
}
