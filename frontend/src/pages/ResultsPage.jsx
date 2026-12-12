import React, { useEffect, useState } from "react";
import { useParams, Link } from "react-router-dom";
import * as signalR from "@microsoft/signalr";
import {
  ResponsiveContainer,
  AreaChart,
  Area,
  LineChart,
  Line,
  XAxis,
  YAxis,
  Tooltip,
  CartesianGrid
} from "recharts";
import {
  Radio,
  Lock,
  Copy,
  Check,
  TrendingUp,
  Award,
  MessageSquare,
  ThumbsUp,
  Pin,
  ArrowLeft
} from "lucide-react";
import { pollApi, getHubUrl } from "../services/api";
import { getCreatorSecret } from "../utils/voterIdentity";

// SignalR retry schedule (ms): try at once, then 2s, 5s, 10s, 30s, then every 30s.
const RECONNECT_DELAYS = [0, 2000, 5000, 10000, 30000];
const reconnectPolicy = {
  nextRetryDelayInMilliseconds: ({ previousRetryCount }) =>
    RECONNECT_DELAYS[Math.min(previousRetryCount, RECONNECT_DELAYS.length - 1)]
};

// "2026-12-10T14:05:00Z" -> "21:05" (viewer's local time) for chart axes.
const formatMinute = (value) =>
  value ? new Date(value).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }) : "";

export default function ResultsPage() {
  const { code } = useParams();
  const [results, setResults] = useState(null);
  const [activeTab, setActiveTab] = useState("bars");
  // connecting | live | reconnecting | offline
  const [hubStatus, setHubStatus] = useState("connecting");
  const wsConnected = hubStatus === "live";
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [copied, setCopied] = useState(false);
  const [qaInput, setQaInput] = useState("");
  const [creatorSecret, setCreatorSecret] = useState(() => getCreatorSecret(code));
  const [optionImages, setOptionImages] = useState([]);

  // Image links live on the poll detail, so load them once next to the results.
  useEffect(() => {
    let active = true;
    pollApi
      .getPoll(code)
      .then((poll) => {
        if (active) setOptionImages(poll.optionImages || []);
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, [code]);

  useEffect(() => {
    let mounted = true;

    pollApi
      .getResults(code)
      .then((data) => {
        if (mounted) setResults(data);
      })
      .catch((err) => {
        if (mounted) setError(err.message || "Failed to load results.");
      })
      .finally(() => {
        if (mounted) setLoading(false);
      });

    const connection = new signalR.HubConnectionBuilder()
      .withUrl(getHubUrl())
      .withAutomaticReconnect(reconnectPolicy)
      .build();

    connection.on("ResultsUpdated", (updated) => {
      if (mounted) setResults(updated);
    });

    connection.on("PollClosed", (updated) => {
      if (mounted) setResults(updated);
    });

    connection.onreconnecting(() => {
      if (mounted) setHubStatus("reconnecting");
    });

    // After a reconnect the server has forgotten our group, and votes may have
    // arrived while we were offline: re-join, then reload the latest snapshot.
    connection.onreconnected(() => {
      if (!mounted) return;
      setHubStatus("live");
      connection
        .invoke("JoinPoll", code)
        .catch(() => {})
        .then(() => pollApi.getResults(code))
        .then((data) => {
          if (mounted && data) setResults(data);
        })
        .catch(() => {});
    });

    connection.onclose(() => {
      if (mounted) setHubStatus("offline");
    });

    connection
      .start()
      .then(() => {
        if (mounted) setHubStatus("live");
        return connection.invoke("JoinPoll", code);
      })
      .catch(() => {
        if (mounted) setHubStatus("offline");
      });

    return () => {
      mounted = false;
      connection.invoke("LeavePoll", code).catch(() => {});
      connection.stop();
    };
  }, [code]);

  const handleClosePoll = async () => {
    let secret = creatorSecret;
    if (!secret) {
      secret = window.prompt("Enter creator secret to close this poll:") || "";
      setCreatorSecret(secret);
    }
    if (!secret) return;

    try {
      const updated = await pollApi.closePoll(code, secret);
      setResults(updated);
    } catch (err) {
      alert(err.message);
    }
  };

  const handleCopyShareLink = async () => {
    await navigator.clipboard.writeText(`${window.location.origin}/poll/${code}`);
    setCopied(true);
    setTimeout(() => setCopied(false), 2000);
  };

  const handleAddQa = async (e) => {
    e.preventDefault();
    if (!qaInput.trim()) return;
    try {
      await pollApi.addQa(code, qaInput);
      setQaInput("");
    } catch (err) {
      alert(err.message);
    }
  };

  const handleUpvoteQa = async (qId) => {
    const upvotedKey = `qa_up_${qId}`;
    if (localStorage.getItem(upvotedKey)) return;
    try {
      await pollApi.upvoteQa(code, qId);
      localStorage.setItem(upvotedKey, "1");
    } catch (err) {
      alert(err.message);
    }
  };

  const handlePinQa = async (qId) => {
    if (!creatorSecret) return;
    try {
      await pollApi.togglePinQa(code, qId, creatorSecret);
    } catch (err) {
      alert(err.message);
    }
  };

  if (loading) {
    return <div className="text-center py-16 text-slate-500">Loading live results...</div>;
  }

  if (!results) {
    return <div className="text-center py-16 text-rose-600">{error || "Poll not found."}</div>;
  }

  const isClosed = results.status === "Closed" || results.isExpired;
  const topOption = results.analytics?.topOptionTrend;

  return (
    <div className="space-y-6">
      {/* Merit Feature: Final Summary Banner when closed/expired */}
      {isClosed && (
        <div className="bg-slate-900 text-white rounded-2xl p-5 flex flex-col sm:flex-row sm:items-center justify-between gap-4">
          <div className="flex items-start gap-3">
            <Award className="w-6 h-6 text-amber-400 shrink-0 mt-0.5" />
            <div>
              <h2 className="font-bold text-base">
                Final Poll Summary {results.isExpired ? "(Expired Automatically)" : "(Closed by Creator)"}
              </h2>
              <p className="text-sm text-slate-300 mt-0.5">
                Total responses collected: <strong>{results.totalVotes}</strong>
                {topOption
                  ? ` · Winning choice: "${topOption.label}" (${topOption.percentage}%)`
                  : ""}
              </p>
            </div>
          </div>
          <span className="inline-flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wider bg-slate-800 px-3 py-1.5 rounded-full">
            <Lock className="w-3.5 h-3.5" />
            Finalized
          </span>
        </div>
      )}

      {/* Header Card */}
      <div className="bg-white rounded-2xl shadow-sm border border-slate-200 p-6 sm:p-8">
        <div className="flex flex-wrap items-center justify-between gap-3 mb-4">
          <div className="flex items-center gap-2">
            <Link
              to={`/poll/${code}`}
              className="inline-flex items-center gap-1 text-xs font-semibold text-slate-600 hover:text-indigo-600 mr-2"
            >
              <ArrowLeft className="w-3.5 h-3.5" />
              Voting Page
            </Link>
            <span
              className={`inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-xs font-semibold ${
                wsConnected
                  ? "bg-emerald-50 text-emerald-700"
                  : hubStatus === "reconnecting"
                    ? "bg-amber-50 text-amber-700"
                    : "bg-slate-100 text-slate-600"
              }`}
            >
              <Radio className={`w-3.5 h-3.5 ${wsConnected || hubStatus === "reconnecting" ? "animate-pulse" : ""}`} />
              {wsConnected
                ? "SignalR Live Connected"
                : hubStatus === "reconnecting"
                  ? "Reconnecting..."
                  : hubStatus === "offline"
                    ? "Offline (refresh to retry)"
                    : "Connecting..."}
            </span>
          </div>

          <div className="flex items-center gap-2">
            <button
              onClick={handleCopyShareLink}
              className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg border border-slate-200 text-xs font-semibold text-slate-700 hover:bg-slate-50"
            >
              {copied ? <Check className="w-3.5 h-3.5 text-emerald-600" /> : <Copy className="w-3.5 h-3.5" />}
              {copied ? "Copied Link" : "Share Poll"}
            </button>

            {!isClosed && creatorSecret && (
              <button
                onClick={handleClosePoll}
                className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-rose-600 text-white text-xs font-semibold hover:bg-rose-700"
              >
                <Lock className="w-3.5 h-3.5" />
                Close Poll
              </button>
            )}
          </div>
        </div>

        <h1 className="text-2xl font-bold text-slate-900 mb-1">{results.question}</h1>
        <p className="text-sm text-slate-500 mb-6">
          {results.totalVotes} {results.totalVotes === 1 ? "vote" : "votes"} recorded
          {results.averageRating !== null && results.averageRating !== undefined
            ? ` · Average Rating: ${results.averageRating} / 5.0 ★`
            : ""}
        </p>

        {/* View Switcher: Live Bars vs Distinction Analytics Dashboard */}
        <div className="flex gap-2 border-b border-slate-200 mb-6">
          <button
            onClick={() => setActiveTab("bars")}
            className={`pb-2.5 px-3 text-sm font-semibold border-b-2 transition ${
              activeTab === "bars"
                ? "border-indigo-600 text-indigo-600"
                : "border-transparent text-slate-500 hover:text-slate-800"
            }`}
          >
            Live Results
          </button>
          <button
            onClick={() => setActiveTab("analytics")}
            className={`pb-2.5 px-3 text-sm font-semibold border-b-2 inline-flex items-center gap-1.5 transition ${
              activeTab === "analytics"
                ? "border-indigo-600 text-indigo-600"
                : "border-transparent text-slate-500 hover:text-slate-800"
            }`}
          >
            <TrendingUp className="w-4 h-4" />
            Analytics Dashboard
          </button>
        </div>

        {activeTab === "bars" ? (
          <div>
            {results.questionType === "OpenText" ? (
              <div className="space-y-3">
                {results.textResponses.length === 0 ? (
                  <p className="text-sm text-slate-500 py-6 text-center">
                    No open-text responses submitted yet.
                  </p>
                ) : (
                  results.textResponses.map((item, idx) => (
                    <div
                      key={idx}
                      className="p-4 rounded-xl bg-slate-50 border border-slate-200 flex justify-between items-start gap-4"
                    >
                      <p className="text-sm text-slate-800 font-medium">{item.text}</p>
                      <span className="text-xs text-slate-400 shrink-0">
                        {new Date(item.votedAt).toLocaleTimeString()}
                      </span>
                    </div>
                  ))
                )}
              </div>
            ) : (
              <div className="space-y-4">
                {results.optionResults.map((opt) => (
                  <div key={opt.index} className="space-y-1.5">
                    <div className="flex items-center justify-between text-sm">
                      <span className="font-semibold text-slate-800 flex items-center gap-2">
                        {optionImages[opt.index] && (
                          <img
                            src={optionImages[opt.index]}
                            alt=""
                            loading="lazy"
                            referrerPolicy="no-referrer"
                            className="w-8 h-8 object-cover rounded border border-slate-200"
                          />
                        )}
                        {opt.label}
                      </span>
                      <span className="font-mono text-slate-600">
                        {opt.count} ({opt.percentage}%)
                      </span>
                    </div>
                    <div className="w-full h-4 bg-slate-100 rounded-full overflow-hidden">
                      <div
                        className="h-full bg-indigo-600 rounded-full transition-all duration-700 ease-out"
                        style={{ width: `${opt.percentage}%` }}
                      />
                    </div>
                  </div>
                ))}
              </div>
            )}
          </div>
        ) : (
          /* Distinction Feature: Analytics Dashboard */
          <div className="space-y-6">
            <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
              <div className="p-4 rounded-xl bg-slate-50 border border-slate-200">
                <p className="text-xs font-semibold uppercase text-slate-500">Total Votes</p>
                <p className="text-2xl font-bold text-slate-900 mt-1">{results.totalVotes}</p>
              </div>
              <div className="p-4 rounded-xl bg-slate-50 border border-slate-200">
                <p className="text-xs font-semibold uppercase text-slate-500">Peak Voting Minute</p>
                <p className="text-sm font-bold text-slate-900 mt-1">
                  {results.analytics?.peakVotingMinute
                    ? `${formatMinute(results.analytics.peakVotingMinute.minuteUtc)} (${results.analytics.peakVotingMinute.votes} votes)`
                    : "No votes yet"}
                </p>
              </div>
              <div className="p-4 rounded-xl bg-slate-50 border border-slate-200">
                <p className="text-xs font-semibold uppercase text-slate-500">Top Option Trend</p>
                <p className="text-sm font-bold text-indigo-600 mt-1">
                  {topOption ? `${topOption.label} (${topOption.percentage}%)` : "N/A"}
                </p>
              </div>
            </div>

            <p className="text-xs font-semibold uppercase text-slate-500 -mb-4">Votes Over Time</p>
            <div className="h-64 w-full">
              {results.analytics?.timeline?.length > 0 ? (
                <ResponsiveContainer width="100%" height="100%">
                  <AreaChart data={results.analytics.timeline}>
                    <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" />
                    <XAxis dataKey="minuteUtc" tickFormatter={formatMinute} tick={{ fontSize: 12 }} />
                    <YAxis allowDecimals={false} tick={{ fontSize: 12 }} />
                    <Tooltip labelFormatter={formatMinute} />
                    <Area
                      type="monotone"
                      dataKey="votes"
                      name="Votes per Minute"
                      stroke="#4f46e5"
                      fill="#e0e7ff"
                      strokeWidth={2}
                    />
                  </AreaChart>
                </ResponsiveContainer>
              ) : (
                <div className="h-full flex items-center justify-center text-sm text-slate-400">
                  Votes over time chart appears as soon as votes arrive.
                </div>
              )}
            </div>

            {/* Distinction: votes per minute for the currently leading option */}
            <p className="text-xs font-semibold uppercase text-slate-500 -mb-4">
              Top Option Trend{topOption ? ` · ${topOption.label}` : ""}
            </p>
            <div className="h-64 w-full">
              {results.analytics?.topOptionTimeline?.length > 0 ? (
                <ResponsiveContainer width="100%" height="100%">
                  <LineChart data={results.analytics.topOptionTimeline}>
                    <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" />
                    <XAxis dataKey="minuteUtc" tickFormatter={formatMinute} tick={{ fontSize: 12 }} />
                    <YAxis allowDecimals={false} tick={{ fontSize: 12 }} />
                    <Tooltip labelFormatter={formatMinute} />
                    <Line
                      type="monotone"
                      dataKey="votes"
                      name={topOption ? `Votes for "${topOption.label}"` : "Votes"}
                      stroke="#4f46e5"
                      strokeWidth={2}
                      dot={{ r: 3 }}
                    />
                  </LineChart>
                </ResponsiveContainer>
              ) : (
                <div className="h-full flex items-center justify-center text-sm text-slate-400">
                  Top option trend appears as soon as votes arrive.
                </div>
              )}
            </div>
          </div>
        )}
      </div>

      {/* Distinction Feature: Anonymous Live Q&A Mode */}
      {results.allowQa && (
        <div className="bg-white rounded-2xl shadow-sm border border-slate-200 p-6 sm:p-8">
          <div className="flex items-center gap-2 mb-4">
            <MessageSquare className="w-5 h-5 text-indigo-600" />
            <h2 className="text-lg font-bold text-slate-900">Anonymous Audience Q&A</h2>
          </div>

          <form onSubmit={handleAddQa} className="flex gap-2 mb-6">
            <input
              type="text"
              maxLength={300}
              placeholder="Ask an anonymous question alongside the poll..."
              value={qaInput}
              onChange={(e) => setQaInput(e.target.value)}
              className="flex-1 px-4 py-2.5 rounded-xl border border-slate-300 text-sm outline-none focus:border-indigo-600"
            />
            <button
              type="submit"
              className="px-4 py-2.5 rounded-xl bg-slate-900 text-white text-sm font-semibold hover:bg-slate-800 transition"
            >
              Ask
            </button>
          </form>

          <div className="space-y-3">
            {results.qaQuestions?.length === 0 ? (
              <p className="text-sm text-slate-400 text-center py-4">
                No audience questions yet. Be the first to ask!
              </p>
            ) : (
              results.qaQuestions.map((qa) => (
                <div
                  key={qa.id}
                  className={`p-4 rounded-xl border flex items-center justify-between gap-4 ${
                    qa.isPinned
                      ? "bg-amber-50/60 border-amber-300"
                      : "bg-slate-50 border-slate-200"
                  }`}
                >
                  <div>
                    {qa.isPinned && (
                      <span className="inline-flex items-center gap-1 text-[11px] font-bold uppercase text-amber-700 mb-1">
                        <Pin className="w-3 h-3" /> Pinned by Creator
                      </span>
                    )}
                    <p className="text-sm font-medium text-slate-800">{qa.content}</p>
                  </div>

                  <div className="flex items-center gap-2 shrink-0">
                    <button
                      onClick={() => handleUpvoteQa(qa.id)}
                      className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-white border border-slate-200 text-xs font-semibold text-slate-700 hover:border-indigo-500"
                    >
                      <ThumbsUp className="w-3.5 h-3.5" />
                      {qa.upvotes}
                    </button>
                    {creatorSecret && (
                      <button
                        onClick={() => handlePinQa(qa.id)}
                        title="Pin or unpin question"
                        className={`p-1.5 rounded-lg border ${
                          qa.isPinned
                            ? "bg-amber-100 border-amber-300 text-amber-800"
                            : "bg-white border-slate-200 text-slate-500 hover:text-slate-800"
                        }`}
                      >
                        <Pin className="w-3.5 h-3.5" />
                      </button>
                    )}
                  </div>
                </div>
              ))
            )}
          </div>
        </div>
      )}
    </div>
  );
}
