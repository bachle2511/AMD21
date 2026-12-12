import React, { useEffect, useState } from "react";
import { useParams, useNavigate, Link } from "react-router-dom";
import { Star, Lock, BarChart2, Clock, CheckCircle2 } from "lucide-react";
import { pollApi } from "../services/api";
import {
  getOrCreateVoterToken,
  hasVotedLocally,
  markPollVotedLocally
} from "../utils/voterIdentity";

export default function VotePage() {
  const { code } = useParams();
  const navigate = useNavigate();
  const [poll, setPoll] = useState(null);
  const [selectedIndex, setSelectedIndex] = useState(null);
  const [textResponse, setTextResponse] = useState("");
  const [loading, setLoading] = useState(true);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState("");
  const alreadyVoted = hasVotedLocally(code);

  useEffect(() => {
    let active = true;
    pollApi
      .getPoll(code)
      .then((data) => {
        if (active) setPoll(data);
      })
      .catch((err) => {
        if (active) setError(err.message || "Poll not found.");
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [code]);

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError("");
    setSubmitting(true);

    try {
      const voterToken = getOrCreateVoterToken();
      await pollApi.submitVote(code, {
        optionIndex: poll.questionType === "OpenText" ? null : selectedIndex,
        textResponse: poll.questionType === "OpenText" ? textResponse : null,
        voterToken
      });
      markPollVotedLocally(code);
      navigate(`/poll/${code}/results`);
    } catch (err) {
      if (err.status === 409) {
        markPollVotedLocally(code);
      }
      setError(err.message || "Unable to submit vote.");
    } finally {
      setSubmitting(false);
    }
  };

  if (loading) {
    return <div className="text-center py-16 text-slate-500">Loading poll...</div>;
  }

  if (!poll) {
    return (
      <div className="max-w-lg mx-auto bg-white p-8 rounded-2xl border border-slate-200 text-center">
        <p className="text-rose-600 font-semibold mb-4">{error || "Poll not found"}</p>
        <Link to="/" className="text-indigo-600 font-semibold hover:underline">
          Create a new poll
        </Link>
      </div>
    );
  }

  const isClosed = poll.status === "Closed" || poll.isExpired;

  return (
    <div className="max-w-xl mx-auto bg-white rounded-2xl shadow-sm border border-slate-200 p-6 sm:p-8">
      <div className="flex items-center justify-between gap-2 mb-4">
        <span className="text-xs font-mono bg-slate-100 text-slate-600 px-2.5 py-1 rounded-md">
          Code: {poll.code}
        </span>
        {poll.expiresAt && (
          <span className="inline-flex items-center gap-1 text-xs text-slate-500">
            <Clock className="w-3.5 h-3.5" />
            Expires: {new Date(poll.expiresAt).toLocaleString()}
          </span>
        )}
      </div>

      <h1 className="text-2xl font-bold text-slate-900 mb-6">{poll.question}</h1>

      {isClosed ? (
        <div className="p-4 rounded-xl bg-amber-50 border border-amber-200 text-amber-800 mb-6 flex items-start gap-3">
          <Lock className="w-5 h-5 shrink-0 mt-0.5" />
          <div>
            <p className="font-semibold text-sm">Voting is closed</p>
            <p className="text-xs mt-0.5">
              This poll is no longer accepting new responses. View the final results below.
            </p>
          </div>
        </div>
      ) : alreadyVoted ? (
        <div className="p-4 rounded-xl bg-emerald-50 border border-emerald-200 text-emerald-800 mb-6 flex items-start gap-3">
          <CheckCircle2 className="w-5 h-5 shrink-0 mt-0.5" />
          <div>
            <p className="font-semibold text-sm">You have already voted on this poll</p>
            <p className="text-xs mt-0.5">
              Each participant can vote once. Head over to the live results page to watch updates in real time.
            </p>
          </div>
        </div>
      ) : (
        <form onSubmit={handleSubmit} className="space-y-5">
          {error && (
            <div className="p-3.5 rounded-xl bg-rose-50 border border-rose-200 text-rose-700 text-sm">
              {error}
            </div>
          )}

          {poll.questionType === "Rating" && (
            <div className="flex items-center justify-center gap-3 py-4">
              {[0, 1, 2, 3, 4].map((idx) => {
                const active = selectedIndex !== null && idx <= selectedIndex;
                return (
                  <button
                    key={idx}
                    type="button"
                    onClick={() => setSelectedIndex(idx)}
                    className="p-2 transition transform hover:scale-110"
                  >
                    <Star
                      className={`w-10 h-10 ${
                        active ? "fill-amber-400 text-amber-400" : "text-slate-300"
                      }`}
                    />
                  </button>
                );
              })}
            </div>
          )}

          {(poll.questionType === "MultipleChoice" || poll.questionType === "YesNo") && (
            <div className="space-y-2.5">
              {poll.options.map((option, idx) => (
                <label
                  key={idx}
                  className={`flex items-center gap-3 p-4 rounded-xl border cursor-pointer transition ${
                    selectedIndex === idx
                      ? "border-indigo-600 bg-indigo-50/70 ring-1 ring-indigo-600"
                      : "border-slate-200 hover:border-slate-300"
                  }`}
                >
                  <input
                    type="radio"
                    name="poll-option"
                    checked={selectedIndex === idx}
                    onChange={() => setSelectedIndex(idx)}
                    className="w-4 h-4 text-indigo-600"
                  />
                  {poll.optionImages?.[idx] && (
                    <img
                      src={poll.optionImages[idx]}
                      alt={option}
                      loading="lazy"
                      referrerPolicy="no-referrer"
                      className="w-16 h-16 object-cover rounded-lg border border-slate-200 shrink-0"
                    />
                  )}
                  <span className="font-medium text-slate-800">{option}</span>
                </label>
              ))}
            </div>
          )}

          {poll.questionType === "OpenText" && (
            <textarea
              rows={4}
              required
              maxLength={500}
              placeholder="Type your response here..."
              value={textResponse}
              onChange={(e) => setTextResponse(e.target.value)}
              className="w-full p-3.5 rounded-xl border border-slate-300 focus:border-indigo-600 outline-none text-sm"
            />
          )}

          <button
            type="submit"
            disabled={
              submitting ||
              (poll.questionType !== "OpenText" && selectedIndex === null) ||
              (poll.questionType === "OpenText" && !textResponse.trim())
            }
            className="w-full py-3.5 px-6 rounded-xl bg-indigo-600 hover:bg-indigo-700 disabled:opacity-50 text-white font-semibold transition"
          >
            {submitting ? "Submitting Vote..." : "Submit Vote"}
          </button>
        </form>
      )}

      <div className="mt-6 pt-5 border-t border-slate-100 flex items-center justify-between text-sm">
        <span className="text-slate-500">{poll.totalVotes} total votes cast</span>
        <Link
          to={`/poll/${code}/results`}
          className="inline-flex items-center gap-1.5 font-semibold text-indigo-600 hover:text-indigo-700"
        >
          <BarChart2 className="w-4 h-4" />
          View Live Results
        </Link>
      </div>
    </div>
  );
}
