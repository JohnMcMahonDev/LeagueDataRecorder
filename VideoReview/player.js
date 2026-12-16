"use strict";
(() => {
  const $ = id => document.getElementById(id);
  const video = $("video"), audio = $("audio");
  const state = { media: null, cues: [], prefixEnds: [], cardKey: "", captions: true,
    reviewBookmarks: [], reviewKey: "", hoverTime: null, laneValues: [], lastEconomyKey: "",
    fights: [], visibleFights: [], fightLayoutKey: "", activeFight: null, fightHover: null, fightHoverTimer: null,
    objectiveCalls: [], visibleObjectives: [], objectiveLayoutKey: "", objectiveRevision: 0, activeObjectiveKey: "", selectedObjective: "",
    objectiveEvents: [], visibleTaken: [], takenLayoutKey: "", takenRevision: 0, takenStatus: "", activeTaken: "",
    timelineSelection: ["fights", "calls", "objectives", "gold", "lanes", "outlook", "review"], timelinesVisible: false, gold: [], goldStatus: "", goldLayoutKey: "", goldMaxGap: 15, goldInterpolate: false, toneVisible: [],
    tone: [], toneStatus: "", toneWindowSeconds: 20, toneSmoothingSeconds: 60, toneAudioShift: 0, toneRevision: 0, toneLayoutKey: "", activeTone: null,
    laneRevision: 0, lanes: [], laneStatus: "", laneMaxGap: 105, laneLayoutKey: "",
    offset: 0, audioCorrection: 0, captionAudioShift: 0, audioBuffering: false, muted: false, volume: .8, rate: 1, playing: false, buffering: false,
    loading: false, mediaFailed: false, movingHost: false, fullscreen: false, pendingSeek: null, frame: null, captionStatus: "",
    playRevision: 0, transportRevision: 0, playPending: new Map(), alignAudio: false,
    audioBlocked: false, lastAudioSeek: -Infinity };
  const post = data => window.chrome?.webview?.postMessage(data);
  const master = () => state.media?.video ? video : audio;
  const hasMedia = () => Boolean(state.media?.video || state.media?.audio);
  const duration = () => Number.isFinite(master().duration) ? master().duration : 0;
  const clamp = (n, lo, hi) => Math.min(hi, Math.max(lo, n));
  const finite = n => typeof n === "number" && Number.isFinite(n);
  function time(n) {
    n = Math.max(0, Math.floor(n || 0));
    const mm = Math.floor(n / 60), ss = String(n % 60).padStart(2, "0");
    return mm >= 60 ? `${Math.floor(mm / 60)}:${String(mm % 60).padStart(2, "0")}:${ss}` : `${String(mm).padStart(2, "0")}:${ss}`;
  }
  function status(text, error = false) {
    $("status").hidden = !text;
    $("status").textContent = text;
    $("status").title = text;
    $("status").classList.toggle("error", error);
  }
  function regularStatus() {
    if (!hasMedia()) return;
    const note = state.captionStatus || state.media.timingNote ||
      (state.media.audio ? "Space to play · ← / → to seek" : "No separate voice recording · Captions follow the saved transcript");
    status(note);
  }
  function controls() {
    const active = hasMedia();
    $("clipToggle").disabled = !(state.media?.video && state.media?.audio);
    for (const id of ["play", "back", "forward", "seek"]) $(id).disabled = !active;
    // Native paused/waiting state changes during seeks and buffering. The
    // transport button reflects the user request, so it remains stable.
    const paused = !active || !state.playing;
    $("play").textContent = paused ? "Play" : "Pause";
    $("play").setAttribute("aria-label", paused ? "Play" : "Pause");
    $("elapsed").textContent = time(active ? master().currentTime : 0);
    $("duration").textContent = time(duration());
    $("seek").value = duration() ? String(master().currentTime / duration() * 1000) : "0";
    $("seek").setAttribute("aria-valuetext", `${$("elapsed").textContent} of ${$("duration").textContent}`);
    highlightFight();
    renderObjectiveTimeline();
    highlightObjectiveCall();
    renderTakenTimeline(); highlightTaken();
    renderToneTimeline(); highlightTone();
    renderGoldTimeline(); highlightGold();
    renderLaneTimeline(); updateEconomy(); renderReviewFlags();
    renderLoading();
  }
  function closeFightList(returnFocus = false) {
    const open = !$("fightList").hidden;
    if (open) hideFightTooltip();
    $("fightList").hidden = true;
    $("fightListToggle").setAttribute("aria-expanded", "false");
    if (open && returnFocus) $("fightListToggle").focus();
  }
  function prepareFights(fights) {
    state.fights = (Array.isArray(fights) ? fights : [])
      .filter(f => f && finite(f.start) && finite(f.end) && f.end > f.start && f.end > 0 &&
        finite(f.gameStart) && finite(f.gameEnd) && f.gameStart >= 0 && f.gameEnd > f.gameStart)
      .sort((a, b) => a.start - b.start)
      .map((f, i) => {
        const kills = Number.isInteger(f.kills) && f.kills >= 0 ? f.kills : 0;
        const scored = Number.isInteger(f.allyKills) && f.allyKills >= 0 && Number.isInteger(f.enemyKills) &&
          f.enemyKills >= 0 && f.allyKills + f.enemyKills === kills;
        const expected = f.allyKills > f.enemyKills ? "win" : f.allyKills < f.enemyKills ? "loss" : "even";
        const outcome = scored && f.outcome === expected ? expected : "unknown";
        return { ...f, number: Number.isInteger(f.id) && f.id > 0 ? f.id : i + 1, kills, outcome,
          allyKills: outcome === "unknown" ? null : f.allyKills, enemyKills: outcome === "unknown" ? null : f.enemyKills,
          participants: typeof f.participants === "string" ? f.participants : "",
          outcomeNote: typeof f.outcomeNote === "string" ? f.outcomeNote : "Ally team or kill attribution is unavailable.",
          champions: (Array.isArray(f.champions) ? f.champions : []).filter(c => c && typeof c.champion === "string") };
      });
    hideFightTooltip();
    closeFightList();
    state.fightLayoutKey = "";
    renderFightTimeline();
  }
  function fightLabel(fight) {
    return `Fight · ${time(fight.gameStart)}–${time(fight.gameEnd)} · ${fight.kills} ${fight.kills === 1 ? "kill" : "kills"}`;
  }
  function fightResult(fight) {
    const label = { win: "Ally win", loss: "Ally loss", even: "Even trade", unknown: "Outcome unknown" }[fight.outcome];
    return label + (fight.allyKills !== null ? ` · ${fight.allyKills}–${fight.enemyKills}` : "");
  }
  function hideFightTooltip() {
    if (state.fightHoverTimer !== null) clearTimeout(state.fightHoverTimer);
    state.fightHoverTimer = null;
    state.fightHover?.anchor.removeAttribute("aria-describedby");
    state.fightHover = null;
    $("fightTooltip").hidden = true;
    $("fightTooltip").replaceChildren();
  }
  function scheduleFightTooltipHide() {
    if (state.fightHoverTimer !== null) clearTimeout(state.fightHoverTimer);
    state.fightHoverTimer = setTimeout(() => {
      state.fightHoverTimer = null;
      const anchor = state.fightHover?.anchor;
      if (anchor && document.activeElement === anchor && anchor.matches(":focus-visible")) return;
      hideFightTooltip();
    }, 150);
  }
  function showFightTooltip(fight, anchor) {
    hideFightTooltip();
    const card = $("fightTooltip");
    state.fightHover = { fight, anchor };
    anchor.setAttribute("aria-describedby", "fightTooltip");
    card.dataset.outcome = fight.outcome;
    const title = document.createElement("div"); title.className = "fight-card-title";
    const name = document.createElement("strong"); name.textContent = "Fight";
    const result = document.createElement("span"); result.className = "fight-result"; result.textContent = fightResult(fight);
    title.append(name, result);
    const timing = document.createElement("div"); timing.className = "fight-card-time";
    timing.textContent = `${time(fight.gameStart)}–${time(fight.gameEnd)} game time · video ${time(fight.start)}`;
    card.append(title, timing);
    const groups = [["ally", "Allies"], ["enemy", "Enemies"], ["blue", "Blue team"], ["red", "Red team"], ["unknown", "Team unknown"]];
    for (const [side, label] of groups) {
      const people = fight.champions.filter(c => (groups.some(g => g[0] === c.side) ? c.side : "unknown") === side);
      if (!people.length) continue;
      const team = document.createElement("section"); team.className = "fight-team"; team.dataset.side = side;
      const heading = document.createElement("div"); heading.className = "fight-team-label";
      heading.textContent = label;
      const portraits = document.createElement("div"); portraits.className = "fight-champions";
      for (const person of people) {
        const champion = person.champion || "Unknown champion";
        const item = document.createElement("div"); item.className = "fight-champion";
        const killsKnown = Number.isInteger(person.kills) && person.kills >= 0;
        const deathsKnown = Number.isInteger(person.deaths) && person.deaths >= 0;
        const killText = killsKnown ? `${person.kills} ${person.kills === 1 ? "kill" : "kills"}` : "Kills unknown";
        const deathText = deathsKnown ? `${person.deaths} ${person.deaths === 1 ? "death" : "deaths"}` : "Deaths unknown";
        const stats = killsKnown || deathsKnown ? `${killText} · ${deathText}` : "Kill/death details unavailable";
        item.title = champion + (typeof person.name === "string" && person.name ? ` · ${person.name}` : "") + `\n${stats}`;
        item.setAttribute("role", "img");
        item.setAttribute("aria-label", item.title);
        const fallback = () => {
          const image = document.createElement("span"); image.className = "fight-icon fallback";
          image.textContent = champion === "Unknown champion" ? "?" : champion.slice(0, 2).toUpperCase();
          image.setAttribute("aria-hidden", "true"); return image;
        };
        let icon;
        if (typeof person.icon === "string" && /^data:image\/(?:png|jpeg|webp);base64,/.test(person.icon)) {
          icon = document.createElement("img"); icon.className = "fight-icon"; icon.alt = champion; icon.src = person.icon;
          icon.addEventListener("error", () => icon.replaceWith(fallback()), { once: true });
        } else icon = fallback();
        const portrait = document.createElement("span"); portrait.className = "fight-portrait";
        portrait.append(icon);
        if (deathsKnown && person.deaths > 0) {
          portrait.classList.toggle("died", true);
          const death = document.createElement("span"); death.className = "fight-death-mark";
          death.textContent = "×"; death.setAttribute("aria-hidden", "true"); portrait.append(death);
        }
        if (killsKnown && person.kills > 0) {
          const tally = document.createElement("span"); tally.className = "fight-kill-tallies";
          tally.setAttribute("aria-hidden", "true");
          for (let i = 0; i < Math.min(5, person.kills); i++) {
            const tick = document.createElement("span"); tick.className = "fight-kill-tick"; tally.append(tick);
          }
          if (person.kills > 5) {
            const extra = document.createElement("span"); extra.className = "fight-kill-extra"; extra.textContent = "+"; tally.append(extra);
          }
          portrait.append(tally);
        }
        const caption = document.createElement("span"); caption.className = "fight-champion-name"; caption.textContent = champion;
        item.append(portrait, caption); portraits.append(item);
      }
      team.append(heading, portraits); card.append(team);
    }
    if (!fight.champions.length) {
      const missing = document.createElement("div"); missing.className = "fight-card-note";
      missing.textContent = fight.participants || "Champion identities are unavailable."; card.append(missing);
    }
    if (fight.champions.length) {
      const legend = document.createElement("div"); legend.className = "fight-card-legend";
      legend.textContent = "× died · | kill · + more · hover for counts";
      card.append(legend);
    }
    const note = document.createElement("div"); note.className = "fight-card-note"; note.textContent = fight.outcomeNote;
    card.append(note);
    const target = anchor.getBoundingClientRect();
    const roomAbove = Math.max(0, target.top - 16), roomBelow = Math.max(0, window.innerHeight - target.bottom - 16);
    const above = roomAbove >= roomBelow;
    // A short player must keep the marker clickable. Limit the card to the
    // available side of its anchor and let the champion card scroll if needed.
    card.style.maxHeight = `${Math.max(1, above ? roomAbove : roomBelow)}px`;
    card.hidden = false;
    const bounds = card.getBoundingClientRect();
    const left = clamp(target.left + target.width / 2 - bounds.width / 2, 8, Math.max(8, window.innerWidth - bounds.width - 8));
    const top = above ? Math.max(8, target.top - bounds.height - 8) : target.bottom + 8;
    card.style.left = `${left}px`; card.style.top = `${top}px`;
  }
  function attachFightTooltip(element, fight) {
    element.addEventListener("pointerenter", () => showFightTooltip(fight, element));
    element.addEventListener("pointerleave", scheduleFightTooltipHide);
    element.addEventListener("focus", () => showFightTooltip(fight, element));
    element.addEventListener("blur", scheduleFightTooltipHide);
  }
  function jumpToFight(fight) {
    // This is a video position, unlike transcript seeks. Voice and caption
    // corrections must never move a game event on the timeline.
    hideFightTooltip();
    seekMedia(Math.max(0, fight.start));
    closeFightList(true);
  }
  function renderFightTimeline() {
    const shown = timelineVisible("fights") && Boolean(state.media?.video);
    $("fightTimeline").hidden = !shown;
    if (!shown) {
      hideFightTooltip();
      state.visibleFights = []; state.activeFight = null; state.fightLayoutKey = "";
      $("fightMarkers").replaceChildren(); $("fightList").replaceChildren();
      $("fightCount").textContent = "";
      closeFightList();
      return;
    }
    const length = duration(), width = $("fightMarkers").clientWidth;
    const key = `${length}:${width}`;
    if (key === state.fightLayoutKey) return;
    hideFightTooltip();
    state.fightLayoutKey = key;
    state.visibleFights = length > 0 ? state.fights.filter(f => f.start < length && f.end > 0) : [];
    const note = state.media.fightStatus || "Estimated fight windows from saved kills and assists.";
    const count = state.visibleFights.length;
    $("fightTimeline").title = note;
    $("fightCount").textContent = count ? String(count) : "—";
    $("fightCount").title = `${count} of ${state.fights.length} estimated fights in this video. ${note}`;
    $("fightListToggle").disabled = count === 0;
    $("fightMarkers").classList.toggle("fight-empty", count === 0);
    const markers = [], entries = [];
    for (const fight of state.visibleFights) {
      const label = fightLabel(fight);
      const detail = `${label} (game time) · ${fightResult(fight)}\n${fight.participants}\nJump to video ${time(fight.start)}. Includes the fight lead-in.`;
      const marker = document.createElement("button");
      marker.type = "button"; marker.className = "fight-marker";
      marker.textContent = fight.allyKills !== null ? `${fight.allyKills}–${fight.enemyKills}` : "?"; marker.title = "";
      marker.dataset.scored = String(fight.allyKills !== null && fight.kills > 0);
      if (fight.allyKills !== null && fight.kills > 0)
        marker.style.setProperty("--ally-share", `${fight.allyKills / fight.kills * 100}%`);
      marker.setAttribute("aria-label", detail);
      marker.dataset.fight = String(fight.number);
      marker.dataset.outcome = fight.outcome;
      attachFightTooltip(marker, fight);
      const start = clamp(fight.start, 0, length), end = clamp(fight.end, 0, length);
      const size = Math.min(width, Math.max(32, (end - start) / length * width));
      marker.style.width = `${size}px`;
      marker.style.left = `${clamp(start / length * width, 0, width - size)}px`;
      marker.addEventListener("click", () => jumpToFight(fight));
      markers.push(marker);
      const entry = document.createElement("button");
      entry.type = "button"; entry.className = "fight-entry";
      entry.textContent = label; entry.title = "";
      entry.setAttribute("aria-label", detail);
      entry.dataset.fight = String(fight.number);
      entry.dataset.outcome = fight.outcome;
      attachFightTooltip(entry, fight);
      const result = document.createElement("span"); result.className = "fight-entry-result";
      result.textContent = fightResult(fight);
      const people = document.createElement("span");
      people.className = "fight-participants"; people.textContent = fight.participants;
      entry.append(result, people); entry.addEventListener("click", () => jumpToFight(fight));
      entries.push(entry);
    }
    $("fightMarkers").replaceChildren(...markers);
    if (!count) {
      $("fightMarkers").textContent = !length && state.fights.length ? "Loading fight positions…" :
        state.fights.length ? "No detected fights within this video." : note;
      closeFightList();
    }
    const heading = document.createElement("div");
    heading.className = "fight-list-heading";
    heading.textContent = "Kill score: allies–enemies · green / red: share of kills · gray: unknown";
    $("fightList").replaceChildren(heading, ...entries);
    state.activeFight = null;
    highlightFight();
  }
  function highlightFight() {
    const seconds = state.media?.video ? video.currentTime : -1;
    const current = state.visibleFights.find(f => seconds >= Math.max(0, f.start) && seconds < f.end)?.number ?? null;
    if (current === state.activeFight) return;
    state.activeFight = current;
    for (const element of document.querySelectorAll("[data-fight]")) {
      if (Number(element.dataset.fight) === current) element.setAttribute("aria-current", "true");
      else element.removeAttribute("aria-current");
    }
  }
  function closeObjectiveList(returnFocus = false) {
    const open = !$("objectiveList").hidden;
    $("objectiveList").hidden = true;
    $("objectiveListToggle").setAttribute("aria-expanded", "false");
    for (const marker of $("objectiveMarkers").querySelectorAll("[aria-expanded]")) marker.setAttribute("aria-expanded", "false");
    if (open && returnFocus) $("objectiveListToggle").focus();
  }
  function prepareObjectiveCalls(calls) {
    const ids = new Set();
    state.objectiveCalls = (Array.isArray(calls) ? calls : []).filter(c => c && typeof c.id === "string" && c.id.length > 0 &&
      finite(c.start) && c.start >= 0 && finite(c.end) && c.end >= c.start && typeof c.label === "string" && c.label.trim() &&
      !ids.has(c.id) && ids.add(c.id)).map(c => ({ ...c, label: c.label.slice(0, 120),
        speaker: typeof c.speaker === "string" && c.speaker.trim() ? c.speaker : "Unassigned",
        champion: typeof c.champion === "string" ? c.champion : "",
        role: ["top", "jungle", "mid", "adc", "support", "coach", "overlap"].includes(c.role) ? c.role : "unknown",
        callKind: c.category === "Summoner" ? "summoner" : c.category === "Jungle <15:00" ? "tracking" : "objective"
      })).sort((a, b) => a.start - b.start);
    state.objectiveRevision++; state.activeObjectiveKey = "";
    if (!state.objectiveCalls.some(c => c.id === state.selectedObjective)) state.selectedObjective = "";
    closeObjectiveList(); renderObjectiveTimeline(); highlightObjectiveCall();
  }
  const callType = cue => ({ summoner: "Summoner spell", tracking: "Tracking", objective: "Objective call" }[cue.callKind] || "Objective call");
  const objectiveVideoTime = cue => cue.start + state.captionAudioShift + state.offset + (state.media?.video ? totalAudioOffset() : 0);
  function jumpToObjective(cue) {
    hideFightTooltip(); closeFightList();
    state.selectedObjective = cue.id;
    seekComms(cue.start);
    closeObjectiveList(true);
    highlightObjectiveCall();
  }
  // Merge overlapping call intervals and marker hit areas at the current scale.
  // Recompute on resize; the individual call IDs and seek positions stay intact.
  function groupCallMarkers(cues, length, width, videoTime) {
    if (!(length > 0 && width > 0)) return [];
    const groups = [];
    function bounds(group) {
      group.size = Math.min(width, group.calls.length > 1 ? Math.max(40, 24 + String(group.calls.length).length * 7) : 17);
      group.left = clamp(group.start / length * width, 0, Math.max(0, width - group.size));
      group.right = Math.max(group.left + group.size, clamp(group.end / length * width, 0, width));
    }
    for (const cue of [...cues].sort((a, b) => a.start - b.start)) {
      const start = videoTime(cue);
      const group = { calls: [cue], start, end: start + Math.max(0, cue.end - cue.start) };
      bounds(group);
      while (groups.length && (group.left <= groups.at(-1).right + 4 || group.start <= groups.at(-1).end)) {
        const previous = groups.pop();
        group.calls = [...previous.calls, ...group.calls];
        group.start = Math.min(previous.start, group.start); group.end = Math.max(previous.end, group.end);
        bounds(group);
      }
      groups.push(group);
    }
    return groups;
  }
  function openCallGroup(calls, marker) {
    const open = marker.getAttribute("aria-expanded") !== "true";
    closeObjectiveList();
    if (!open) return;
    closeTakenList(); closeFightList(); hideFightTooltip(); closeToneDetails();
    const ids = new Set(calls.map(c => c.id));
    for (const entry of $("objectiveList").querySelectorAll("[data-objective]")) entry.hidden = !ids.has(entry.dataset.objective);
    $("objectiveList").querySelector(".fight-list-heading").textContent = `${calls.length} grouped calls · choose a call to jump to its timestamp`;
    $("objectiveList").hidden = false;
    $("objectiveListToggle").setAttribute("aria-expanded", "true");
    marker.setAttribute("aria-expanded", "true");
    $("objectiveList").querySelector("button:not([hidden])")?.focus();
  }
  function renderObjectiveTimeline() {
    const shown = timelineVisible("calls") && hasMedia() && state.objectiveCalls.length > 0;
    $("objectiveTimeline").hidden = !shown;
    if (!shown) {
      if (state.objectiveLayoutKey === "hidden") return;
      state.visibleObjectives = []; state.objectiveLayoutKey = "";
      $("objectiveMarkers").replaceChildren(); $("objectiveList").replaceChildren();
      $("objectiveCount").textContent = ""; $("objectiveBanner").hidden = true;
      $("objectiveLabel").textContent = ""; $("objectiveBy").textContent = ""; $("objectivePortrait").replaceChildren();
      closeObjectiveList(); state.activeObjectiveKey = ""; state.objectiveLayoutKey = "hidden"; return;
    }
    const length = duration(), width = $("objectiveMarkers").clientWidth;
    const key = `${state.objectiveRevision}:${length}:${width}:${state.captionAudioShift}:${state.offset}:${state.media?.audioOffset}:${state.audioCorrection}`;
    if (key === state.objectiveLayoutKey) return;
    state.objectiveLayoutKey = key;
    state.visibleObjectives = length > 0 ? state.objectiveCalls.filter(c => objectiveVideoTime(c) >= 0 && objectiveVideoTime(c) < length) : [];
    $("objectiveCount").textContent = String(state.visibleObjectives.length);
    $("objectiveCount").title = `${state.visibleObjectives.length} of ${state.objectiveCalls.length} calls in this recording`;
    $("objectiveListToggle").disabled = state.visibleObjectives.length === 0;
    $("objectiveMarkers").classList.toggle("objective-empty", !state.visibleObjectives.length);
    const markers = [], entries = [];
    const groups = groupCallMarkers(state.visibleObjectives, length, width, objectiveVideoTime);
    closeObjectiveList();
    for (let index = 0; index < groups.length; index++) {
      const group = groups[index], cue = group.calls[0], grouped = group.calls.length > 1;
      const description = group.calls.map(c => `${callType(c)} · ${c.label} · ${c.speaker} · ${time(objectiveVideoTime(c))}`).join("\n");
      const marker = document.createElement("button"); marker.type = "button"; marker.className = "objective-marker";
      marker.title = grouped ? `${group.calls.length} calls · click to choose\n${description}` : description;
      marker.dataset.objectives = JSON.stringify(group.calls.map(c => c.id));
      const kinds = [...new Set(group.calls.map(c => c.callKind))];
      marker.dataset.callKind = kinds.length === 1 ? kinds[0] : "mixed";
      marker.setAttribute("aria-label", marker.title);
      const nextPosition = groups[index + 1]?.left ?? width;
      const markerWidth = grouped ? group.size : Math.max(group.size, Math.min(170, nextPosition - group.left - 4, width - group.left));
      marker.style.left = `${group.left}px`; marker.style.width = `${markerWidth}px`;
      const symbol = document.createElement("span"); symbol.className = "objective-symbol"; symbol.setAttribute("aria-hidden", "true");
      const inline = document.createElement("span"); inline.className = grouped ? "call-group-count" : "objective-inline-label";
      inline.textContent = grouped ? String(group.calls.length) : cue.label; inline.hidden = !grouped && markerWidth < 60;
      marker.append(symbol, inline);
      if (grouped) {
        marker.classList.add("call-group");
        marker.setAttribute("aria-haspopup", "true"); marker.setAttribute("aria-controls", "objectiveList");
        marker.setAttribute("aria-expanded", "false");
        marker.addEventListener("click", () => openCallGroup(group.calls, marker));
      } else marker.addEventListener("click", () => jumpToObjective(cue));
      markers.push(marker);
    }
    for (const cue of state.visibleObjectives) {
      const description = `${callType(cue)} · ${cue.label} · ${cue.speaker} · ${time(objectiveVideoTime(cue))}`;
      const entry = document.createElement("button"); entry.type = "button"; entry.className = "objective-entry";
      entry.dataset.objective = cue.id; entry.dataset.callKind = cue.callKind; entry.setAttribute("aria-label", description);
      const at = document.createElement("span"); at.className = "objective-entry-time";
      at.textContent = `${time(objectiveVideoTime(cue))} · ${cue.speaker}`;
      const kind = document.createElement("span"); kind.className = "call-type"; kind.textContent = callType(cue);
      const label = document.createElement("strong"); label.textContent = cue.label;
      entry.append(at, kind, label); entry.addEventListener("click", () => jumpToObjective(cue)); entries.push(entry);
    }
    $("objectiveMarkers").replaceChildren(...markers);
    if (!markers.length) {
      $("objectiveMarkers").textContent = !length ? "Loading call positions…" : "No calls within this recording.";
      closeObjectiveList();
    }
    const heading = document.createElement("div"); heading.className = "fight-list-heading";
    heading.textContent = "Calls · recording time · click to jump";
    $("objectiveList").replaceChildren(heading, ...entries);
    state.activeObjectiveKey = "";
  }
  function highlightObjectiveCall() {
    const shift = state.captionAudioShift + state.offset + (state.media?.video ? totalAudioOffset() : 0);
    const at = hasMedia() ? master().currentTime - shift : -Infinity;
    const active = state.objectiveCalls.filter(c => at >= c.start - .10 && at < Math.max(c.start + 5, c.end + 2));
    const cue = active.find(c => c.id === state.selectedObjective) || active[active.length - 1];
    if (!active.some(c => c.id === state.selectedObjective)) state.selectedObjective = "";
    const key = cue ? JSON.stringify([cue.id, cue.label, cue.speaker, cue.role, cue.champion, cue.icon]) : "";
    if (key === state.activeObjectiveKey) return;
    state.activeObjectiveKey = key;
    $("objectiveBanner").hidden = !cue;
    $("objectiveLabel").textContent = cue?.label || "";
    $("objectiveBy").textContent = cue ? cue.speaker + (cue.champion ? " · " + cue.champion : "") : "";
    $("objectiveBanner").dataset.role = cue?.role || "unknown";
    $("objectivePortrait").replaceChildren(...(cue ? [callerPortrait({ ...cue, label: cue.speaker })] : []));
    for (const element of document.querySelectorAll("[data-objective],[data-objectives]")) {
      if (cue && (element.dataset.objective === cue.id || JSON.parse(element.dataset.objectives || "[]").includes(cue.id))) element.setAttribute("aria-current", "true");
      else element.removeAttribute("aria-current");
    }
  }
  function setVolume() {
    audio.volume = state.volume; audio.muted = state.muted;
    video.volume = state.volume; video.muted = Boolean(state.media?.audio) || state.muted;
    $("mute").textContent = state.muted ? "Muted" : "Sound";
    $("mute").setAttribute("aria-pressed", String(state.muted));
  }
  function closeTakenList(returnFocus = false) {
    const open = !$("takenList").hidden;
    $("takenList").hidden = true;
    $("takenListToggle").setAttribute("aria-expanded", "false");
    if (open && returnFocus) $("takenListToggle").focus();
  }
  function prepareTaken(events, note) {
    const ids = new Set();
    state.objectiveEvents = (Array.isArray(events) ? events : []).filter(e => e && typeof e.id === "string" && e.id &&
      finite(e.start) && finite(e.gameTime) && e.gameTime >= 0 && typeof e.label === "string" && e.label.trim() &&
      !ids.has(e.id) && ids.add(e.id)).map(e => ({ ...e, label: e.label.slice(0, 120),
        side: ["ally", "enemy", "blue", "red"].includes(e.side) ? e.side : "unknown" })).sort((a, b) => a.start - b.start);
    state.takenStatus = typeof note === "string" ? note : "Recorded captures from saved live game events.";
    state.takenRevision++; state.takenLayoutKey = ""; state.activeTaken = "";
    closeTakenList(); renderTakenTimeline(); highlightTaken();
  }
  const takenSide = e => ({ ally: "Allies", enemy: "Enemies", blue: "Blue team", red: "Red team", unknown: "Team unknown" }[e.side]);
  function jumpToTaken(event) {
    hideFightTooltip(); closeFightList(); closeObjectiveList();
    // These are video coordinates. Never pass them through seekComms or any voice correction.
    seekMedia(Math.max(0, event.start)); closeTakenList(true);
  }
  // Riot's shipped minimap icons, sourced from CommunityDragon and embedded for offline use.
  function objectiveIcon(kind, label = "") {
    let key = kind;
    if (kind === "dragon") {
      const element = /(?:cloud|air)/i.test(label) ? "cloud" : /(?:infernal|fire)/i.test(label) ? "infernal" :
        /(?:mountain|earth)/i.test(label) ? "mountain" : /(?:ocean|water)/i.test(label) ? "ocean" :
        /hextech/i.test(label) ? "hextech" : /chemtech/i.test(label) ? "chemtech" : "";
      if (element) key = "dragon_" + element;
    }
    const img = document.createElement("img"); img.alt = ""; img.setAttribute("aria-hidden", "true");
    img.src = objectiveIcons[key] || objectiveIcons.dragon;
    return img;
  }
  function renderTakenTimeline() {
    const shown = timelineVisible("objectives") && Boolean(state.media?.video);
    $("takenTimeline").hidden = !shown;
    if (!shown) {
      state.visibleTaken = []; state.takenLayoutKey = "hidden";
      $("takenMarkers").replaceChildren(); $("takenList").replaceChildren(); $("takenCount").textContent = "";
      closeTakenList(); return;
    }
    const length = duration(), width = $("takenMarkers").clientWidth;
    const key = `${state.takenRevision}:${length}:${width}`;
    if (key === state.takenLayoutKey) return;
    state.takenLayoutKey = key;
    state.visibleTaken = length > 0 ? state.objectiveEvents.filter(e => e.start >= 0 && e.start < length) : [];
    $("takenCount").textContent = state.visibleTaken.length ? String(state.visibleTaken.length) : "—";
    $("takenTimeline").title = state.takenStatus;
    $("takenCount").title = `${state.visibleTaken.length} recorded captures in this video. ${state.takenStatus}`;
    $("takenListToggle").disabled = !state.visibleTaken.length;
    $("takenMarkers").classList.toggle("taken-empty", !state.visibleTaken.length);
    const groups = [], entries = [], markers = [];
    for (const e of state.visibleTaken) {
      const pos = clamp(e.start / length * width, 2, Math.max(2, width - 24));
      const prior = groups[groups.length - 1];
      // Close repeated grub/structure captures share one icon. The list below
      // retains every original event and its exact time/click target.
      if (prior && pos - prior.pos < 30) {
        prior.events.push(e); prior.lastPos = pos;
      } else groups.push({ events: [e], pos, lastPos: pos });
      const entry = document.createElement("button"); entry.type = "button"; entry.className = "taken-entry";
      entry.dataset.taken = e.id; entry.dataset.side = e.side;
      const at = document.createElement("span"); at.className = "taken-entry-time"; at.textContent = time(e.gameTime);
      const label = document.createElement("strong"); label.textContent = `${e.label} · ${takenSide(e)}`;
      entry.setAttribute("aria-label", `${label.textContent} · game ${time(e.gameTime)} · video ${time(e.start)}`);
      entry.append(at, label); entry.addEventListener("click", () => jumpToTaken(e)); entries.push(entry);
    }
    for (let i = 0; i < groups.length; i++) {
      const group = groups[i], e = group.events[0];
      const marker = document.createElement("button"); marker.type = "button"; marker.className = "taken-marker";
      marker.style.left = `${group.pos}px`; marker.dataset.side = group.events.every(x => x.side === e.side) ? e.side : "unknown";
      marker.dataset.takenIds = JSON.stringify(group.events.map(x => x.id));
      const text = group.events.map(x => `${x.label} · ${takenSide(x)} · ${time(x.gameTime)}`).join("; ");
      marker.title = `${text} · game ${time(e.gameTime)}`;
      marker.setAttribute("aria-label", `${marker.title}. Open Objectives for every event time.`);
      const symbol = document.createElement("span"); symbol.className = "taken-symbol"; symbol.dataset.kind = e.kind;
      symbol.setAttribute("aria-hidden", "true");
      symbol.append(objectiveIcon(e.kind, e.label));
      marker.append(symbol);
      if (group.events.length > 1) {
        const badge = document.createElement("span"); badge.className = "taken-group-count";
        badge.textContent = String(group.events.length); marker.append(badge);
        marker.setAttribute("aria-haspopup", "true");
      }
      marker.addEventListener("click", () => {
        if (group.events.length === 1) { jumpToTaken(e); return; }
        closeFightList(); hideFightTooltip(); closeObjectiveList();
        $("takenList").hidden = false; $("takenListToggle").setAttribute("aria-expanded", "true");
        const ids = new Set(group.events.map(x => x.id));
        for (const entry of $("takenList").querySelectorAll("[data-taken]")) entry.hidden = !ids.has(entry.dataset.taken);
        $("takenList").querySelector("button:not([hidden])")?.focus();
      }); markers.push(marker);
    }
    $("takenMarkers").replaceChildren(...markers);
    if (!markers.length) $("takenMarkers").textContent = length ? state.takenStatus || "No recorded objective captures." : "Loading capture positions…";
    const heading = document.createElement("div"); heading.className = "fight-list-heading";
    heading.textContent = "Objectives · game time · click to jump";
    $("takenList").replaceChildren(heading, ...entries); state.activeTaken = "";
  }
  function highlightTaken() {
    const at = state.media?.video ? video.currentTime : -Infinity;
    const active = new Set(state.visibleTaken.filter(e => at >= e.start && at < e.start + 4).map(e => e.id));
    const key = [...active].join("|"); if (key === state.activeTaken) return; state.activeTaken = key;
    for (const element of document.querySelectorAll("[data-taken],[data-taken-ids]")) {
      const ids = element.dataset.takenIds ? JSON.parse(element.dataset.takenIds) : [element.dataset.taken];
      if (ids.some(id => active.has(id))) element.setAttribute("aria-current", "true"); else element.removeAttribute("aria-current");
    }
  }
  function pause() {
    state.playing = false;
    state.playRevision++;
    holdPlayback();
    state.buffering = state.audioBuffering = false;
    if (state.frame !== null) cancelAnimationFrame(state.frame);
    state.frame = null;
    controls(); renderCaptions(true);
  }
  function unload(element) { element.pause(); element.removeAttribute("src"); element.load(); }
  function closeToneDetails() {
    $("toneDetails").hidden = true;
    $("toneToggle").setAttribute("aria-expanded", "false");
  }
  const toneVideoTime = seconds => seconds + state.toneAudioShift + (state.media?.video ? totalAudioOffset() : 0);
  const toneScore = value => Math.round(clamp(value, 0, 1) * 100);
  function toneDescription(cue) {
    return `${time(Math.max(0, toneVideoTime(cue.start)))}–${time(Math.max(0, toneVideoTime(cue.end)))} · Team Outlook ${toneScore(cue.valence)}/100` +
      ` · ${state.toneSmoothingSeconds}s rolling average · ${state.toneWindowSeconds}s audio context (estimated vocal tone)`;
  }
  function prepareTone(tone, audioShift) {
    state.toneAnalyzed = finite(tone?.durationSeconds) && tone.durationSeconds > 0;
    const unique = new Map();
    for (const cue of Array.isArray(tone?.segments) ? tone.segments : [])
      if (cue && finite(cue.start) && finite(cue.end) && cue.end > cue.start && finite(cue.valence))
        unique.set(`${cue.start}:${cue.end}`, { ...cue, valence: clamp(cue.valence, 0, 1) });
    state.tone = [...unique.values()].sort((a, b) => a.start - b.start || a.end - b.end);
    state.toneWindowSeconds = Number.isInteger(tone?.windowSeconds) && tone.windowSeconds >= 5 && tone.windowSeconds <= 60 ? tone.windowSeconds : 20;
    state.toneSmoothingSeconds = Number.isInteger(tone?.smoothingSeconds) && tone.smoothingSeconds > 0 ? tone.smoothingSeconds : 60;
    state.toneStatus = typeof tone?.status === "string" ? tone.status : "Select Transcribe to add team Outlook.";
    state.toneAudioShift = finite(audioShift) ? audioShift : 0;
    state.toneRevision++; state.toneLayoutKey = ""; state.activeTone = null;
    $("toneStatus").textContent = state.toneStatus;
    $("toneReadout").textContent = "Hover or focus a window for the team's smoothed Outlook. Click to listen.";
    $("toneHint").textContent = "0–100 · 60s rolling average · silence returns to 50 · click to seek";
    renderToneTimeline(); highlightTone();
  }
  function toneColor(value) {
    const v = clamp(value, 0, 1), low = [191, 121, 135], middle = [140, 158, 170], high = [94, 184, 162];
    const from = v < .5 ? low : middle, to = v < .5 ? middle : high, mix = v < .5 ? v * 2 : (v - .5) * 2;
    return `rgb(${from.map((x, i) => Math.round(x + (to[i] - x) * mix)).join(",")})`;
  }
  // Shape-preserving cubic interpolation keeps every observed high/low point
  // and cannot overshoot the neighboring measurements like a generic spline.
  function outlookCurve(source) {
    // Clipping a shifted recording can put several points at the same pixel.
    // Collapse them before calculating slopes so SVG never receives NaN/Infinity.
    const points = [];
    for (const point of source.filter(p => finite(p.x) && finite(p.y)).sort((a, b) => a.x - b.x)) {
      if (points.length && point.x - points.at(-1).x < .000001) points[points.length - 1] = point;
      else points.push(point);
    }
    if (!points.length) return "";
    if (points.length === 1) return `M${points[0].x},${points[0].y}`;
    const slopes = points.slice(1).map((p, i) => (p.y - points[i].y) / (p.x - points[i].x));
    const tangents = points.map((p, i) => i === 0 ? slopes[0] : i === points.length - 1 ? slopes.at(-1) :
      slopes[i - 1] * slopes[i] <= 0 ? 0 : 2 / (1 / slopes[i - 1] + 1 / slopes[i]));
    for (let i = 0; i < slopes.length; i++) {
      if (slopes[i] === 0) { tangents[i] = tangents[i + 1] = 0; continue; }
      const a = tangents[i] / slopes[i], b = tangents[i + 1] / slopes[i], norm = a * a + b * b;
      if (norm > 9) { const factor = 3 / Math.sqrt(norm); tangents[i] = factor * a * slopes[i]; tangents[i + 1] = factor * b * slopes[i]; }
    }
    let d = `M${points[0].x},${points[0].y}`;
    for (let i = 0; i < points.length - 1; i++) {
      const a = points[i], b = points[i + 1], step = (b.x - a.x) / 3;
      d += ` C${a.x + step},${a.y + tangents[i] * step} ${b.x - step},${b.y - tangents[i + 1] * step} ${b.x},${b.y}`;
    }
    return d;
  }
  function outlookSilence(cues, length) {
    if (length <= 0) return [];
    if (!cues.length) return state.toneAnalyzed ? [{ start: 0, end: length }] : [];
    const gaps = [];
    let end = 0;
    for (const cue of cues) {
      const start = clamp(toneVideoTime(cue.start), 0, length);
      if (start > end) gaps.push({ start: end, end: start });
      end = Math.max(end, clamp(toneVideoTime(cue.end), 0, length));
    }
    if (end < length) gaps.push({ start: end, end: length });
    return gaps;
  }
  function outlookPlotPoints(cues, length, width) {
    const y = value => 9 + (1 - clamp(value, 0, 1)) * 86;
    const points = outlookSilence(cues, length).flatMap(gap => [
      { x: gap.start / length * width, y: y(.5) }, { x: gap.end / length * width, y: y(.5) }
    ]);
    for (const cue of cues) points.push({ x: cue.plotTime / length * width, y: y(cue.valence) });
    if (cues.length) {
      if (toneVideoTime(cues[0].start) <= 0) points.push({ x: 0, y: y(cues[0].valence) });
      if (toneVideoTime(cues.at(-1).end) >= length) points.push({ x: width, y: y(cues.at(-1).valence) });
    }
    return points;
  }
  function svgElement(tag, attributes = {}) {
    const node = document.createElementNS("http://www.w3.org/2000/svg", tag);
    for (const [key, value] of Object.entries(attributes)) node.setAttribute(key, String(value));
    return node;
  }
  function renderToneTimeline() {
    const shown = hasMedia() && timelineVisible("outlook"); $("toneTimeline").hidden = !shown;
    if (!shown) { closeToneDetails(); $("toneMarkers").replaceChildren(); $("toneNow").textContent = "—"; state.toneLayoutKey = ""; return; }
    const length = duration(), width = $("toneMarkers").clientWidth;
    const key = `${state.toneRevision}:${length}:${width}:${state.toneAudioShift}:${state.media?.audioOffset}:${state.audioCorrection}`;
    if (key === state.toneLayoutKey) return; state.toneLayoutKey = key;
    state.toneVisible = state.tone.filter(c => toneVideoTime(c.end) > 0 && toneVideoTime(c.start) < length)
      .map((c, id) => ({ ...c, id, plotTime: clamp(toneVideoTime((c.start + c.end) / 2), 0, length) }));
    $("toneBaseline").textContent = `Team Outlook · ${state.toneSmoothingSeconds}s rolling average · ${state.toneWindowSeconds}s audio context · fixed 0–100 scale`;
    $("toneMarkers").replaceChildren();
    $("toneMarkers").setAttribute("aria-valuemin", "0"); $("toneMarkers").setAttribute("aria-valuemax", String(length));
    if ((!state.toneVisible.length && !state.toneAnalyzed) || width <= 0 || length <= 0) {
      const empty = document.createElement("span"); empty.className = "tone-empty"; empty.textContent = "No team Outlook estimate"; empty.title = state.toneStatus;
      $("toneMarkers").append(empty); state.activeTone = null; return;
    }
    const height = 104, top = 9, span = 86;
    const chart = svgElement("svg", { viewBox: `0 0 ${width} ${height}`, preserveAspectRatio: "none", "aria-hidden": "true" });
    const defs = svgElement("defs"), gradient = svgElement("linearGradient", { id: "outlookGradient", gradientUnits: "userSpaceOnUse", x1: 0, y1: top, x2: 0, y2: top + span });
    for (const [offset, color] of [["0%", "#73d7ad"], ["50%", "#a5b5c9"], ["100%", "#f08d9e"]]) gradient.append(svgElement("stop", { offset, "stop-color": color }));
    defs.append(gradient); chart.append(defs);
    for (const value of [0, .5, 1]) {
      const y = top + (1 - value) * span;
      chart.append(svgElement("path", { d: `M0,${y} H${width}`, stroke: value === .5 ? "#718196" : "#405064", "stroke-opacity": .6, "stroke-dasharray": "3 5" }));
      const label = svgElement("text", { x: 3, y: y - 2, fill: "#8d9db2", "font-size": 9 }); label.textContent = String(value * 100); chart.append(label);
    }
    const d = outlookCurve(outlookPlotPoints(state.toneVisible, length, width));
    chart.append(svgElement("path", { id: "outlookLine", d, fill: "none", stroke: "url(#outlookGradient)",
      "stroke-width": 2, "stroke-linecap": "round", "stroke-linejoin": "round" }));
    chart.append(svgElement("circle", { id: "outlookActivePoint", r: 3, fill: "#dce9f4", opacity: 0 }));
    chart.append(svgElement("path", { id: "outlookPlayhead", d: `M0,0 V${height}`, stroke: "#ecf5ff", "stroke-width": 1, opacity: .75 }));
    $("toneMarkers").append(chart); state.activeTone = null;
  }
  function nearestOutlook(videoTime) {
    return state.toneVisible.find(c => toneVideoTime(c.start) <= videoTime && toneVideoTime(c.end) > videoTime) ?? null;
  }
  function highlightTone() {
    if (!hasMedia()) return;
    const now = master().currentTime, width = $("toneMarkers").clientWidth;
    const cursor = $("outlookPlayhead");
    if (cursor && duration() > 0) cursor.setAttribute("transform", `translate(${clamp(now / duration(), 0, 1) * width},0)`);
    $("toneMarkers").setAttribute("aria-valuenow", String(now));
    const cue = state.toneVisible.find(c => toneVideoTime(c.start) <= now && toneVideoTime(c.end) > now);
    const id = cue?.id ?? -1; if (state.activeTone === id) return; state.activeTone = id;
    const silence = state.toneAnalyzed || state.tone.length > 0;
    $("toneNow").textContent = cue ? String(toneScore(cue.valence)) : silence ? "50" : "—";
    $("toneNow").title = cue ? toneDescription(cue) : silence ? "Silence · neutral display (excluded from team average)" : state.toneStatus;
    $("toneMarkers").setAttribute("aria-valuetext", cue ? toneDescription(cue) : silence ? "Silence, neutral 50" : "No measured speech at this time");
    const point = $("outlookActivePoint");
    if (point) {
      point.setAttribute("opacity", cue ? "1" : "0");
      if (cue) {
        point.setAttribute("cx", String(cue.plotTime / duration() * width));
        point.setAttribute("cy", String(9 + (1 - cue.valence) * 86));
        point.setAttribute("fill", toneColor(cue.valence));
      }
    }
  }
  function toggleTimelines(show = $("timelineOverlay").hidden) {
    state.timelinesVisible = show;
    $("timelineOverlay").hidden = !show || !hasMedia();
    $("timelineToggle").setAttribute("aria-expanded", String(show));
    if (!show) { closeFightList(); closeObjectiveList(); closeTakenList(); closeToneDetails(); hideFightTooltip(); }
    else { state.laneLayoutKey = ""; renderFightTimeline(); controls(); }
    savePlayerPreferences();
  }
  function prepareLanes(data) {
    state.lanes = (Array.isArray(data?.matchups) ? data.matchups : []).map(m => ({ ...m,
      samples: (Array.isArray(m.samples) ? m.samples : []).filter(s => finite(s.start) && finite(s.gameTime)).sort((a,b) => a.start-b.start) }));
    state.laneMaxGap = finite(data?.maxGap) ? data.maxGap : 105;
    state.laneStatus = data?.status || "Saved lane matchup histories are unavailable.";
    state.laneRevision++; state.laneLayoutKey = ""; renderLaneTimeline();
  }
  function renderLaneTimeline() {
    const show = Boolean(state.media?.video) && timelineVisible("lanes"); $("laneTimeline").hidden = !show;
    if (!show || $("timelineOverlay").hidden) return;
    const focus = $("focusRole").value;
    const metric = $("laneMetric").value, length = duration(), key = `${metric}:${length}:${state.laneRevision}`;
    if (key === state.laneLayoutKey) return; state.laneLayoutKey = key;
    state.laneValues = []; state.lastEconomyKey = "";
    const rows = $("laneRows"); rows.replaceChildren(); $("laneHint").textContent = state.laneStatus;
    $("laneScale").textContent = "";
    const values = state.lanes.filter(m => !focus || m.role === focus).flatMap(m => m.samples.filter(s => s.start >= 0 && s.start <= length).map(s => s[metric])).filter(finite);
    if (!values.length || length <= 0) { rows.textContent = "No measured lane data for this metric."; return; }
    const max = Math.max(1, ...values.map(Math.abs)), ns = "http://www.w3.org/2000/svg";
    function svgNode(tag, attrs) { const node = document.createElementNS(ns,tag); for (const [k,v] of Object.entries(attrs)) node.setAttribute(k,String(v)); return node; }
    $("laneScale").textContent = "±" + Math.ceil(max).toLocaleString();
    for (const role of ["Top", "Jungle", "Mid", "ADC", "Support"]) {
      if (focus && role !== focus) continue;
      const lane = state.lanes.find(m => m.role === role), row = document.createElement("div"); row.className = "lane-row";
      const label = document.createElement("button"); label.type="button"; label.className="lane-label"; label.textContent = `${role} · ${lane ? `${lane.champion} vs ${lane.enemyChampion}` : "unavailable"}`;
      label.title = lane ? `${lane.player} vs ${lane.opponent}` : "Role mapping unavailable";
      label.title += " · click to focus or restore all roles";
      label.addEventListener("click", () => {
        $("focusRole").value = focus ? "" : role;
        $("trackView").value = "economy"; changeView();
      });
      const graph = document.createElement("button"); graph.type = "button"; graph.className = "lane-graph";
      graph.setAttribute("aria-label", `${role} ${metric} difference; click to seek. Scale −${Math.ceil(max)} to +${Math.ceil(max)}`);
      const svg = svgNode("svg", {viewBox:"0 0 1000 46",preserveAspectRatio:"none","aria-hidden":"true"});
      svg.append(svgNode("line",{x1:0,x2:1000,y1:23,y2:23,stroke:"#556477","stroke-width":1}));
      const samples = lane?.samples || [];
      const x = s => s.start / length * 1000, y = v => 23 - v / max * 21;
      for (let i=0;i<samples.length;i++) {
        const a=samples[i], b=samples[i+1];
        if (finite(a[metric]) && a.start>=0 && a.start<=length) svg.append(svgNode("circle",{cx:x(a),cy:y(a[metric]),r:2,fill:a[metric]>=0?"#84dfb4":"#f19bab"}));
        if (!b || !finite(a[metric]) || !finite(b[metric]) || b.start-a.start>state.laneMaxGap) continue;
        const line = (x1,y1,x2,y2,color) => svg.append(svgNode("line",{x1,y1,x2,y2,stroke:color,"stroke-width":1.8}));
        if (a[metric]*b[metric]<0) {
          const cross=x(a)+(x(b)-x(a))*(-a[metric])/(b[metric]-a[metric]);
          line(x(a),y(a[metric]),cross,23,a[metric]>0?"#84dfb4":"#f19bab"); line(cross,23,x(b),y(b[metric]),b[metric]>0?"#84dfb4":"#f19bab");
        } else line(x(a),y(a[metric]),x(b),y(b[metric]),(a[metric]+b[metric])>=0?"#84dfb4":"#f19bab");
      }
      graph.append(svg);
      const value = document.createElement("span"); value.className = "lane-number";
      state.laneValues.push({ samples, metric, value });
      graph.addEventListener("click", e => { if(e.detail) seekMedia(pointerTime(e)); });
      graph.addEventListener("pointermove", inspectEconomy);
      graph.addEventListener("pointerleave", resetEconomy);
      graph.addEventListener("keydown", e => {
        if (["ArrowLeft","ArrowRight"].includes(e.key)) {
          e.preventDefault(); seekMedia(video.currentTime + (e.key === "ArrowLeft" ? -5 : 5));
        }
      });
      row.append(label,graph,value); rows.append(row);
    }
    updateEconomy();
  }
  function changeView() {
    const overlay = $("timelineOverlay");
    overlay.dataset.view = $("trackView").value;
    if (overlay.dataset.view !== "economy") $("focusRole").value = "";
    overlay.classList.toggle("focus-lane", Boolean($("focusRole").value));
    overlay.scrollTop = 0;
    closeFightList(); closeObjectiveList(); closeTakenList(); closeToneDetails(); hideFightTooltip();
    state.laneLayoutKey = state.goldLayoutKey = state.toneLayoutKey = "";
    state.hoverTime = null; renderFightTimeline(); controls();
  }
  function pointerTime(event) {
    const rect = event.currentTarget.getBoundingClientRect();
    return clamp((event.clientX - rect.left) / Math.max(1, rect.width), 0, 1) * duration();
  }
  function inspectEconomy(e) {
    state.hoverTime = pointerTime(e); updateEconomy(); highlightGold();
  }
  function resetEconomy() {
    state.hoverTime = null; updateEconomy(); highlightGold();
  }
  function laneAt(samples, metric, at) {
    const a = samples.findLast(s => s.start <= at), b = samples.find(s => s.start >= at);
    if (a && finite(a[metric]) && Math.abs(at-a.start) < .01) return a[metric];
    if (!a || !b || !finite(a[metric]) || !finite(b[metric]) || b.start - a.start > state.laneMaxGap) return null;
    return a[metric]+(b[metric]-a[metric])*(at-a.start)/(b.start-a.start);
  }
  function updateEconomy() {
    if ($("timelineOverlay").hidden || !hasMedia() || !duration()) return;
    const at = state.hoverTime ?? master().currentTime;
    const key = [Math.round(at*10),duration(),state.hoverTime !== null].join("|");
    if (key === state.lastEconomyKey) return;
    state.lastEconomyKey = key;
    $("trackCursor").textContent = (state.hoverTime !== null ? "Inspect " : "Video ") + time(at) +
      (state.hoverTime === null ? "  ·  T to hide" : "  ·  click to seek");
    $("timelineOverlay").style.setProperty("--cursor", (at/duration()*100) + "%");
    for(const row of state.laneValues) {
      const delta = laneAt(row.samples, row.metric, at);
      row.value.textContent = delta === null ? "—" : goldText(delta);
      row.value.dataset.sign = delta > 0 ? "plus" : delta < 0 ? "minus" : "zero";
    }
  }
  function setReviewFlags(bookmarks) {
    state.reviewBookmarks = Array.isArray(bookmarks) ? bookmarks.filter(mark => finite(mark.start)) : [];
    state.reviewKey = ""; renderReviewFlags();
  }
  function renderReviewFlags() {
    const flags = $("reviewFlags"), length = duration();
    const key = [timelineVisible("review"),length,state.captionAudioShift,state.offset,state.audioCorrection,state.media?.audioOffset].join("|");
    if (key === state.reviewKey) return;
    state.reviewKey = key; flags.replaceChildren();
    if (hasMedia() && length > 0 && timelineVisible("review")) {
      for (const mark of state.reviewBookmarks) {
        const at = objectiveVideoTime(mark);
        if (at < 0 || at > length) continue;
        const flag = document.createElement("button");
        flag.type = "button"; flag.className = "review-flag";
        flag.title = time(at) + " · Possible conflicting calls · " + mark.text;
        flag.setAttribute("aria-label", flag.title);
        flag.style.left = at/length*100 + "%";
        flag.addEventListener("click", () => seekComms(Math.max(0, mark.start-3)));
        flags.append(flag);
      }
    }
    flags.hidden = !flags.childElementCount;
    $("seekTrack").closest(".timeline").classList.toggle("has-flags", !flags.hidden);
  }
  const clipTime = n => { const m=Math.floor(n/60); return `${m}:${(n-m*60).toFixed(1).padStart(4,"0")}`; };
  function parseClipTime(text) {
    const parts=text.trim().split(":");
    if (!parts.length || parts.length>3 || parts.some(p=>!/^\d+(?:\.\d+)?$/.test(p))) return NaN;
    if (parts.length>1 && parts.slice(1).some(p=>Number(p)>=60)) return NaN;
    return parts.reduce((n,p)=>n*60+Number(p),0);
  }
  $("timelineToggle").addEventListener("click", () => toggleTimelines());
  $("closeTimelines").addEventListener("click", () => { toggleTimelines(false); $("timelineToggle").focus(); });
  $("trackView").addEventListener("change", changeView);
  $("focusRole").addEventListener("change", () => { $("trackView").value = "economy"; changeView(); });
  $("goldLabel").addEventListener("click", () => {
    $("trackView").value = $("trackView").value === "economy" ? "compact" : "economy"; changeView();
  });
  $("goldMarkers").addEventListener("pointermove", inspectEconomy);
  $("goldMarkers").addEventListener("pointerleave", resetEconomy);
  $("laneMetric").addEventListener("change", () => { state.laneLayoutKey=""; renderLaneTimeline(); });
  $("clipToggle").addEventListener("click", () => {
    if (!state.media?.video || !state.media?.audio) return;
    $("clipPanel").hidden = !$("clipPanel").hidden;
    if (!$("clipPanel").hidden) {
      $("clipStart").value=clipTime(Math.max(0,video.currentTime-15)); $("clipEnd").value=clipTime(Math.min(duration(),video.currentTime+15));
      $("clipError").textContent=""; $("clipStart").focus();
    }
  });
  $("closeClip").addEventListener("click",()=>{ $("clipPanel").hidden=true; $("clipToggle").focus(); });
  $("markClipStart").addEventListener("click",()=>{ $("clipStart").value=clipTime(video.currentTime); });
  $("markClipEnd").addEventListener("click",()=>{ $("clipEnd").value=clipTime(video.currentTime); });
  $("exportClip").addEventListener("click",()=>{
    const start=parseClipTime($("clipStart").value), end=parseClipTime($("clipEnd").value);
    if (!finite(start)||!finite(end)||start<0||end<=start||end>duration()+.1) { $("clipError").textContent="Enter start and end inside the video, with end after start (e.g. 10:30)."; return; }
    post({type:"exportClip",start,end}); $("clipPanel").hidden=true;
  });

  function timelineVisible(name) {
    if (!state.timelineSelection.includes(name)) return false;
    // Keep the compact view for measured tracks. The focused views still explain
    // why a particular metric isn't available for the recording.
    if ($("trackView").value !== "compact") return true;
    switch (name) {
      case "fights": return state.fights.length > 0;
      case "objectives": return state.objectiveEvents.length > 0;
      case "outlook": return state.tone.length > 0 || state.toneAnalyzed;
      case "gold": return state.gold.length > 0;
      case "lanes": return state.lanes.length > 0;
      default: return true;
    }
  }
  function closeTimelinePicker() { $("timelinePicker").hidden = true; $("timelineSettings").setAttribute("aria-expanded", "false"); }
  const goldText = value => `${value > 0 ? "+" : value < 0 ? "−" : ""}${Math.round(Math.abs(value)).toLocaleString()}`;
  function prepareGold(gold) {
    state.gold = (Array.isArray(gold?.samples) ? gold.samples : []).filter(c => c && finite(c.start) && finite(c.advantage) &&
      finite(c.allyGold) && c.allyGold >= 0 && finite(c.enemyGold) && c.enemyGold >= 0 && Math.abs(c.advantage - (c.allyGold - c.enemyGold)) < .01)
      .sort((a, b) => a.start - b.start);
    state.goldInterpolate = gold?.interpolate === true;
    state.goldMaxGap = finite(gold?.maxSampleGapSeconds) && gold.maxSampleGapSeconds > 0 ? gold.maxSampleGapSeconds : 15;
    state.goldStatus = gold?.status || "No complete team gold history was saved."; state.goldLayoutKey = "";
    renderGoldTimeline(); highlightGold();
  }
  function goldAt(at) {
    let low = 0, high = state.gold.length;
    while (low < high) { const mid = (low + high) >>> 1; if (state.gold[mid].start <= at) low = mid + 1; else high = mid; }
    const sample = low ? state.gold[low - 1] : null, next = state.gold[low];
    if (!sample || at - sample.start > state.goldMaxGap) return null;
    if (!state.goldInterpolate || Math.abs(at - sample.start) < .001) return sample;
    if (!next || next.start - sample.start > state.goldMaxGap) return null;
    const mix = (at - sample.start) / (next.start - sample.start);
    const allyGold = sample.allyGold + (next.allyGold - sample.allyGold) * mix;
    const enemyGold = sample.enemyGold + (next.enemyGold - sample.enemyGold) * mix;
    return { ...sample, start: at, gameTime: sample.gameTime + (next.gameTime - sample.gameTime) * mix,
      allyGold, enemyGold, advantage: allyGold - enemyGold, estimated: true };
  }

  function renderGoldTimeline() {
    const shown = Boolean(state.media?.video) && timelineVisible("gold"); $("goldTimeline").hidden = !shown;
    if (!shown) { state.goldLayoutKey = ""; return; }
    const length = duration(), width = $("goldMarkers").clientWidth, key = `${length}:${width}:${state.gold.length}`;
    if (state.goldLayoutKey === key) return; state.goldLayoutKey = key; $("goldTimeline").title = state.goldStatus;
    const samples = state.gold.filter(c => c.start >= 0 && c.start <= length);
    const initial = goldAt(0); if (initial && !samples.some(c => c.start === 0)) samples.unshift({ ...initial, start: 0 });
    $("goldScale").textContent = ""; $("goldMarkers").replaceChildren();
    if (!samples.length || length <= 0 || width <= 0) { $("goldMarkers").textContent = "Team gold unavailable"; $("goldMarkers").title = state.goldStatus; return; }
    const max = Math.max(1, ...samples.map(c => Math.abs(c.advantage))), ns = "http://www.w3.org/2000/svg";
    $("goldScale").textContent = "±" + Math.ceil(max).toLocaleString();
    const svg = document.createElementNS(ns, "svg"); svg.setAttribute("viewBox", `0 0 ${width} 38`); svg.setAttribute("preserveAspectRatio", "none"); svg.setAttribute("aria-hidden", "true");
    const zero = document.createElementNS(ns, "path"); zero.setAttribute("d", `M0,19 H${width}`); zero.setAttribute("stroke", "#697787"); zero.setAttribute("stroke-width", "1"); svg.append(zero);
    for (let i = 0; i < samples.length; i++) {
      const c = samples[i], x = c.start / length * width;
      if (state.goldInterpolate) {
        const next = samples[i + 1];
        if (!next || next.start - c.start > state.goldMaxGap) {
          svg.append(svgElement("circle", { cx: x, cy: 19 - c.advantage / max * 16, r: 1.8, fill: c.advantage >= 0 ? "#72d7a4" : "#ed8c9b" })); continue;
        }
        const pieces = [{ x, value: c.advantage }];
        const right = next.start / length * width;
        if (c.advantage * next.advantage < 0) pieces.push({ x: x + (right - x) * (-c.advantage / (next.advantage - c.advantage)), value: 0 });
        pieces.push({ x: right, value: next.advantage });
        for (let j = 0; j < pieces.length - 1; j++) {
          const a = pieces[j], b = pieces[j + 1], y1 = 19 - a.value / max * 16, y2 = 19 - b.value / max * 16;
          const color = a.value + b.value >= 0 ? "#72d7a4" : "#ed8c9b";
          svg.append(svgElement("path", { d: `M${a.x},19 V${y1} L${b.x},${y2} V19 Z`, fill: color, opacity: .25 }),
            svgElement("path", { d: `M${a.x},${y1} L${b.x},${y2}`, fill: "none", stroke: color, "stroke-width": 1.8 }));
        }
        continue;
      }
      const end = Math.min(length, samples[i + 1]?.start ?? length, c.start + state.goldMaxGap);
      if (end <= c.start) continue;
      const right = end / length * width, y = 19 - c.advantage / max * 16, color = c.advantage > 0 ? "#72d7a4" : c.advantage < 0 ? "#ed8c9b" : "#99a8bb";
      const fill = document.createElementNS(ns, "path"); fill.setAttribute("d", `M${x},19 V${y} H${right} V19 Z`); fill.setAttribute("fill", color); fill.setAttribute("opacity", ".25");
      const line = document.createElementNS(ns, "path"); line.setAttribute("d", `M${x},${y} H${right}`); line.setAttribute("stroke", color); line.setAttribute("stroke-width", "1.8");
      svg.append(fill, line);
    }
    $("goldMarkers").append(svg);
  }
  function highlightGold() {
    const cue = state.media?.video ? goldAt(state.hoverTime ?? video.currentTime) : null;
    $("goldNow").textContent = cue ? goldText(cue.advantage) : "—";
    $("goldNow").dataset.advantage = cue ? cue.advantage > 0 ? "ally" : cue.advantage < 0 ? "enemy" : "even" : "unknown";
    $("goldNow").title = cue ? `Allied gold advantage ${goldText(cue.advantage)}${cue.estimated ? " (interpolated between match frames)" : ""} · allies ${Math.round(cue.allyGold).toLocaleString()}, enemies ${Math.round(cue.enemyGold).toLocaleString()} · game ${time(cue.gameTime)}` : state.goldStatus;
  }
  function renderLoading() {
    if (state.mediaFailed) { $("mediaLoading").hidden = true; $("stage").setAttribute("aria-busy", "false"); return; }
    const preparing = !hasMedia() && /loading/i.test($("emptyTitle").textContent);
    const paired = state.media?.video && state.media?.audio;
    const target = paired ? video.currentTime - totalAudioOffset() : 0;
    const audioInRange = paired && target >= 0 && (!finite(audio.duration) || target < audio.duration);
    const seeking = hasMedia() && master().seeking;
    const initial = hasMedia() && state.loading && master().readyState < 2;
    const buffering = state.playing && (state.buffering || state.audioBuffering && (!paired || audioInRange));
    $("mediaLoading").hidden = !(preparing || initial || seeking || buffering);
    $("mediaLoadingText").textContent = seeking ? "Seeking…" : buffering ? "Buffering media…" : "Loading preview…";
    $("stage").setAttribute("aria-busy", String(!$("mediaLoading").hidden));
  }
  function clear(message) {
    pause();
    state.loading = false; state.mediaFailed = false;
    state.media = null; state.cues = []; state.prefixEnds = []; state.cardKey = "";
    state.reviewBookmarks = []; state.reviewKey = ""; state.hoverTime = null; state.laneValues = [];
    state.fights = [];
    state.lanes = []; state.laneLayoutKey = "";
    $("clipPanel").hidden = true;
    state.gold = []; state.goldLayoutKey = ""; state.toneVisible = []; closeTimelinePicker();
    state.tone = []; state.toneAnalyzed = false; state.toneStatus = ""; state.toneLayoutKey = ""; state.activeTone = null;
    closeToneDetails();
    state.objectiveEvents = []; state.visibleTaken = []; state.takenStatus = ""; state.takenLayoutKey = ""; state.activeTaken = "";
    state.objectiveCalls = []; state.objectiveLayoutKey = ""; state.activeObjectiveKey = ""; state.selectedObjective = "";
    state.pendingSeek = null; state.captionStatus = ""; state.buffering = false;
    state.audioBlocked = false; state.alignAudio = false; state.lastAudioSeek = -Infinity;
    unload(video); unload(audio);
    $("title").textContent = "Video review";
    $("captions").replaceChildren();
    $("empty").hidden = false;
    $("emptyTitle").textContent = message || "Select a recording";
    $("emptyDetail").textContent = "Play the video with synchronized voice comms.";
    status("");
    renderFightTimeline();
    controls();
  }
  function prepareCues(cues) {
    const nextBySpeaker = new Map(), prepared = [];
    for (const source of (Array.isArray(cues) ? cues : []).filter(c => finite(c.start) && finite(c.end) && c.end >= c.start)
      .sort((a, b) => a.start - b.start)) {
      const cue = { ...source, words: (source.words || []).filter(w => finite(w.start) && finite(w.end) && w.end >= w.start) };
      const previous = prepared[prepared.length - 1];
      // Join punctuation fragments from the same voice into one readable card.
      if (previous && previous.speaker === cue.speaker && Boolean(previous.overlappingSpeech) === Boolean(cue.overlappingSpeech) &&
          !previous.text.includes("[overlapping speech;") && !cue.text.includes("[overlapping speech;") &&
          cue.start - previous.end <= .25 &&
          cue.end - previous.start <= 4.5 && previous.text.length + cue.text.length < 130) {
        previous.end = Math.max(previous.end, cue.end);
        previous.text += " " + cue.text; previous.words.push(...cue.words);
      } else prepared.push(cue);
    }
    state.cues = prepared.map(c => ({ ...c,
      // Estimated/zero-length word timings are not karaoke timestamps. Show
      // those phrases together instead of making their text appear seconds late.
      revealWords: c.words.length > 0 && c.words.every(w =>
        ["whisper_dtw", "whisper_token"].includes(w.timingSource) && w.end > w.start + .005),
      displayEnd: Math.max(c.end + .6, c.start + 1.2) }));
    // Do not carry a solo attribution into an overlap, or an overlap label into
    // the next solo turn. A missing-text marker ends with its detected activity.
    for (let i = 0; i < state.cues.length; i++) {
      const cue = state.cues[i], next = state.cues[i + 1];
      if (next && cue.end <= next.start)
        cue.displayEnd = Math.min(cue.displayEnd, next.start);
      if (next && (cue.overlappingSpeech || next.overlappingSpeech))
        cue.displayEnd = Math.min(cue.displayEnd, Math.max(cue.end, next.start));
      if (cue.words.some(w => w.text.includes("[overlapping speech; words not recovered]")))
        cue.displayEnd = cue.end;
    }
    for (let i = state.cues.length - 1; i >= 0; i--) {
      const cue = state.cues[i], next = nextBySpeaker.get(cue.speaker);
      if (finite(next)) cue.displayEnd = Math.min(cue.displayEnd, next);
      nextBySpeaker.set(cue.speaker, cue.start);
    }
    let end = 0;
    state.prefixEnds = state.cues.map(c => (end = Math.max(end, c.displayEnd)));
    state.cardKey = ""; renderCaptions(true);
  }
  const totalAudioOffset = () => (state.media?.audioOffset || 0) + state.audioCorrection;
  function captionClock() {
    if (!hasMedia()) return -1;
    if (state.media.audio) {
      const target = state.media.video ? video.currentTime - totalAudioOffset() : audio.currentTime;
      if (target < 0 || video.seeking || state.alignAudio || audio.seeking || audio.readyState < 2 ||
          (finite(audio.duration) && target >= audio.duration)) return -1;
      // The audible media clock is authoritative, including buffering, rate
      // changes, and seeks. Corrections to audio move its captions with it.
      return audio.currentTime - state.captionAudioShift - state.offset;
    }
    return video.currentTime - totalAudioOffset() - state.captionAudioShift - state.offset;
  }
  function visibleText(cue, seconds) {
    if (!cue.revealWords) return cue.text;
    return cue.words.filter(w => w.start <= seconds + .001).map(w => w.text).join(" ");
  }
  function activeCues(t) {
    let lo = 0, hi = state.cues.length;
    while (lo < hi) { const mid = (lo + hi) >>> 1; if (state.cues[mid].start <= t) lo = mid + 1; else hi = mid; }
    const found = [], speakers = new Set();
    for (let i = lo - 1; i >= 0 && state.prefixEnds[i] > t; i--) {
      const cue = state.cues[i];
      if (cue.displayEnd <= t || speakers.has(cue.speaker)) continue;
      speakers.add(cue.speaker); found.push(cue);
      if (found.length === (window.innerHeight < 390 ? 2 : 3)) break;
    }
    return found.reverse();
  }
  function renderCaptions(force = false) {
    const t = captionClock();
    const visible = state.captions ? activeCues(t) : [];
    const key = visible.map(c => c.id + ":" + visibleText(c, t)).join("|");
    if (!force && key === state.cardKey) return;
    state.cardKey = key;
    const cards = visible.map(cue => {
      const card = document.createElement("article"); card.className = "speech";
      card.dataset.role = cue.role;
      card.title = cue.overlappingSpeech
        ? "Simultaneous speakers from saved timings; words are not individually attributed to either voice."
        : cue.speaker || "Unknown speaker";
      let portrait;
      if (cue.overlappingSpeech && cue.participants?.length >= 2) {
        portrait = document.createElement("div"); portrait.className = "portrait-pair";
        portrait.append(...cue.participants.slice(0, 2).map(callerPortrait));
      } else portrait = callerPortrait(cue);
      const content = document.createElement("div"), label = document.createElement("div"), text = document.createElement("div");
      label.className = "speaker";
      const name = document.createElement("strong"); name.textContent = cue.label + (cue.champion ? " · " + cue.champion : "");
      label.append(name);
      text.className = "speech-text"; text.textContent = visibleText(cue, t);
      content.append(label, text); card.append(portrait, content); return card;
    });
    $("captions").replaceChildren(...cards);
  }
  function callerPortrait(person) {
    const fallback = () => {
      const item = document.createElement("span"); item.className = "portrait fallback";
      item.textContent = person.role === "overlap" ? "2+" : person.role === "coach" ? "C" :
        person.role === "unknown" ? "?" : (person.label || "?").slice(0, 2).toUpperCase();
      item.setAttribute("aria-hidden", "true"); return item;
    };
    if (typeof person.icon !== "string" || !/^data:image\/(?:png|jpeg|webp);base64,/.test(person.icon)) return fallback();
    const item = document.createElement("img"); item.className = "portrait";
    item.alt = person.champion || person.label || "Caller"; item.src = person.icon;
    item.addEventListener("error", () => item.replaceWith(fallback()), { once: true });
    return item;
  }
  function holdPlayback() {
    // Transport intent is separate from the native paused state. A seek or
    // buffer underrun holds BOTH clocks without changing the Play/Pause button.
    if (!video.paused || !audio.paused || state.playPending.size) {
      state.transportRevision++;
      state.playPending.clear();
      video.pause(); audio.pause();
    }
  }
  function ensurePlaying(element) {
    if (!state.playing || !element.paused || state.playPending.has(element) || state.audioBlocked) return;
    const ticket = { media: state.media, revision: state.playRevision, transport: state.transportRevision };
    state.playPending.set(element, ticket);
    function failed(error) {
      if (state.media !== ticket.media || state.playRevision !== ticket.revision ||
          state.transportRevision !== ticket.transport || !state.playing) return;
      if (error.name !== "AbortError") {
        pause(); state.audioBlocked = true;
        status(element === audio ? "Voice audio could not play. Press Play to retry." :
          "Could not play this video. Check that the recording is complete and uses a supported codec.", true);
        post({ type: "error", message: error.message });
      }
    }
    try {
      Promise.resolve(element.play()).catch(failed).finally(() => {
        if (state.playPending.get(element) === ticket) {
          state.playPending.delete(element);
          if (element === audio && state.media === ticket.media && state.playing) syncAudio();
        }
      });
    } catch (error) {
      if (state.playPending.get(element) === ticket) state.playPending.delete(element);
      failed(error);
    }
  }
  function syncAudio(force = false) {
    if (!hasMedia()) return;
    const paired = Boolean(state.media.video && state.media.audio);
    if (force && paired) { state.alignAudio = true; holdPlayback(); }
    if (state.pendingSeek !== null) { holdPlayback(); return; }
    const media = master();
    let useAudio = false, drift = 0;
    if (paired) {
      const target = video.currentTime - totalAudioOffset();
      useAudio = target >= 0 && (!finite(audio.duration) || target < audio.duration);
      if (audio.ended && finite(audio.duration) && target >= audio.duration - .10) useAudio = false;
      // play() on an ended element restarts it at zero. If the audio reaches
      // its end ahead of the video, seek it under the barrier before resuming.
      if (useAudio && audio.ended) state.alignAudio = true;
      // The lead-in/lead-out of unequal recordings is a valid silent interval.
      const audioTarget = Math.max(0, finite(audio.duration) ? Math.min(target, audio.duration) : target);
      drift = audioTarget - audio.currentTime;
      const now = performance.now();
      if (useAudio && state.playing && !state.alignAudio && !video.seeking && !audio.seeking &&
          Math.abs(drift) > .10 && now - state.lastAudioSeek >= 250) state.alignAudio = true;
      if (state.alignAudio) {
        holdPlayback();
        if (audio.readyState === 0) return;
        // Retain the latest target while another seek is in flight.
        if (Math.abs(drift) > .025) {
          state.lastAudioSeek = now;
          audio.playbackRate = state.rate;
          audio.currentTime = audioTarget;
          return;
        }
        if (video.seeking || audio.seeking) return;
        state.alignAudio = false;
      }
      if (useAudio && (audio.seeking || audio.readyState < 3)) { holdPlayback(); return; }
      if (!useAudio && !audio.paused) audio.pause();
    }
    if (!state.playing || media.seeking || media.readyState < 3) { holdPlayback(); return; }
    // Ready/seeked events only reconcile this one barrier. Neither stream can
    // advance while the other is seeking or needs more data.
    if (paired && useAudio) {
      const rate = state.rate * clamp(1 + drift * .10, .98, 1.02);
      if (Math.abs(audio.playbackRate - rate) > .001) audio.playbackRate = rate;
      ensurePlaying(audio);
      // Audio device startup can complete after the video is ready. Keep the
      // video clock held until the voice play request has actually completed.
      if (state.playPending.has(audio)) { if (!video.paused) video.pause(); return; }
    }
    ensurePlaying(media);
  }
  function tick() {
    state.frame = null;
    if (!state.playing || !hasMedia()) return;
    syncAudio(); controls(); renderCaptions();
    if (state.playing) state.frame = requestAnimationFrame(tick);
  }
  function togglePlay() {
    if (!hasMedia()) return;
    // Clicking while loading/buffering must pause the pending request too.
    if (state.playing) { pause(); return; }
    state.playRevision++;
    state.playing = true;
    state.audioBlocked = false;
    state.audioBuffering = false;
    if (master().ended) seekMedia(0);
    controls();
    if (state.frame === null) state.frame = requestAnimationFrame(tick);
    syncAudio(true); regularStatus();
  }
  function seekMedia(seconds) {
    if (!hasMedia() || !finite(seconds)) return;
    if (!duration()) { state.pendingSeek = Math.max(0, seconds); return; }
    state.pendingSeek = null;
    holdPlayback();
    master().currentTime = clamp(seconds, 0, duration());
    syncAudio(true); renderCaptions(true); controls();
  }
  function seekComms(seconds) {
    if (!finite(seconds) || !hasMedia()) return;
    seekMedia(seconds + state.captionAudioShift + (state.media.video ? totalAudioOffset() : 0) + state.offset);
  }
  function load(data) {
    clear("Loading video…");
    state.media = data; state.loading = true;
    $("timelineOverlay").hidden = !state.timelinesVisible;
    $("timelineToggle").setAttribute("aria-expanded", String(state.timelinesVisible));
    data.audioOffset = finite(data.audioOffset) ? data.audioOffset : 0;
    state.fullscreen = Boolean(data.fullScreen);
    state.captionStatus = data.captionStatus || "";
    state.offset = finite(data.captionCorrection) ? clamp(data.captionCorrection, -30, 30) : 0;
    state.audioCorrection = finite(data.audioCorrection) ? clamp(data.audioCorrection, -30, 30) : 0;
    state.captionAudioShift = finite(data.captionAudioShift) ? data.captionAudioShift : 0;
    state.audioBuffering = false;
    $("title").textContent = data.title || "Video review";
    $("empty").hidden = Boolean(data.video);
    $("emptyTitle").textContent = "No video saved for this recording";
    $("emptyDetail").textContent = data.audio ? "Voice audio and timed comms are available. Press Play to listen." : "This recording has no saved video or voice audio.";
    setVolume();
    video.playbackRate = audio.playbackRate = state.rate;
    if (data.audio) { audio.src = data.audio; audio.load(); }
    if (data.video) { video.src = data.video; video.load(); }
    setReviewFlags(data.reviewBookmarks);
    prepareCues(data.cues);
    prepareFights(data.fights);
    prepareObjectiveCalls(data.objectiveCalls);
    prepareTaken(data.objectiveEvents, data.objectiveEventStatus);
    prepareTone(data.tone, data.toneAudioShift);
    prepareGold(data.gold);
    prepareLanes(data.lanes);
    if (finite(data.videoSeek)) seekMedia(data.videoSeek);
    else if (finite(data.seek)) seekComms(data.seek);
    regularStatus();
    if (!hasMedia()) status("No playable video or audio was saved for this game.");
    updateFullscreen(); controls();
  }
  // The desktop host waits for this acknowledgement before moving the browser.
  window.leagueReviewBeginMove = () => { state.movingHost = true; };
  function savePlayerPreferences() {
    post({ type: "playerPreferences", preferences: { rate: state.rate, volume: state.volume, muted: state.muted, captions: state.captions, previewCommsVersion: 1, timelineFeaturesVersion: 2, timelines: state.timelineSelection, timelinesVisible: state.timelinesVisible } });
  }
  function restorePlayerPreferences(p) {
    if (!p || typeof p !== "object") return;
    state.rate = [.5, .75, 1, 1.25, 1.5, 2].includes(p.rate) ? p.rate : 1;
    state.volume = finite(p.volume) ? clamp(p.volume, 0, 1) : .8;
    state.timelinesVisible = p.timelinesVisible === true;
    $("timelineOverlay").hidden = !state.timelinesVisible || !hasMedia();
    $("timelineToggle").setAttribute("aria-expanded", String(state.timelinesVisible));
    state.timelineSelection = Array.isArray(p.timelines) ? p.timelines.map(t => t === "valence" ? "outlook" : t).filter(t => ["fights", "calls", "objectives", "gold", "lanes", "outlook", "review"].includes(t)) : ["fights", "calls", "objectives", "gold", "lanes", "outlook", "review"];
    for (const box of $("timelinePicker").querySelectorAll("input")) box.checked = timelineVisible(box.value);
    state.muted = p.muted === true;
    state.captions = p.previewCommsVersion >= 1 ? p.captions !== false : true;
    $("speed").value = String(state.rate); $("volume").value = String(state.volume);
    $("comms").setAttribute("aria-pressed", String(state.captions));
    video.playbackRate = audio.playbackRate = state.rate;
    setVolume(); renderCaptions(true); renderFightTimeline(); controls();
  }
  function updateFullscreen() {
    $("fullscreen").textContent = state.fullscreen ? "Return" : "Expand";
    $("fullscreen").setAttribute("aria-label", state.fullscreen ? "Exit fullscreen" : "Enter fullscreen");
  }
  function receive(data) {
    if (!data || typeof data !== "object") return;
    switch (data.type) {
      case "appearance": {
        const root = document.documentElement;
        for (const key of ["surface", "raised", "ink", "muted", "edge", "primary", "contrast", "accent", "active", "hover", "error", "secondary"]) {
          const color = data.colors?.[key];
          if (typeof color === "string" && /^#[0-9a-f]{6}$/i.test(color)) root.style.setProperty("--ui-" + key, color);
        }
        root.dataset.recorder = data.light ? "light" : "dark";
        break;
      }
      case "preferences": restorePlayerPreferences(data.preferences); break;
      case "hostMoved": state.movingHost = false; if (state.playing) syncAudio(); break;
      case "load": load(data); break;
      case "clear": clear(data.message); break;
      case "captions":
        state.captionStatus = data.captionStatus || "";
        if (finite(data.captionAudioShift)) state.captionAudioShift = data.captionAudioShift;
        setReviewFlags(data.reviewBookmarks);
        prepareCues(data.cues);
        if (Array.isArray(data.objectiveCalls)) prepareObjectiveCalls(data.objectiveCalls);
        prepareTone(data.tone, data.toneAudioShift);
        renderObjectiveTimeline(); highlightObjectiveCall(); regularStatus(); break;
      case "calls":
        if (Array.isArray(data.objectiveCalls)) prepareObjectiveCalls(data.objectiveCalls);
        if (data.tone) prepareTone(data.tone, data.toneAudioShift);
        break;
      case "timelines":
        if (state.media) {
          state.media.fightStatus = data.fightStatus || "";
          prepareFights(data.fights); prepareTaken(data.objectiveEvents, data.objectiveEventStatus); prepareGold(data.gold);
          prepareLanes(data.lanes);
        }
        break;
      case "gold": if (state.media) { prepareGold(data.gold); } break;
      case "fights": if (state.media) { state.media.fightStatus = data.fightStatus || ""; prepareFights(data.fights); } break;
      case "pause": pause(); break;
      case "seek": seekComms(data.seconds); break;
      case "fullscreen": hideFightTooltip(); state.fullscreen = Boolean(data.value); updateFullscreen(); renderCaptions(true); break;
    }
  }
  $("timelineSettings").addEventListener("click", () => {
    const open = $("timelinePicker").hidden; closeFightList(); closeObjectiveList(); closeTakenList(); closeToneDetails(); hideFightTooltip();
    $("timelinePicker").hidden = !open; $("timelineSettings").setAttribute("aria-expanded", String(open));
  });
  for (const box of $("timelinePicker").querySelectorAll("input")) box.addEventListener("change", () => {
    state.timelineSelection = [...$("timelinePicker").querySelectorAll("input:checked")].map(e => e.value);
    state.fightLayoutKey = state.objectiveLayoutKey = state.takenLayoutKey = state.toneLayoutKey = state.goldLayoutKey = "";
    renderFightTimeline(); controls(); savePlayerPreferences();
  });
  $("toneMarkers").addEventListener("pointermove", e => {
    const rect = e.currentTarget.getBoundingClientRect(), at = clamp((e.clientX - rect.left) / Math.max(1, rect.width), 0, 1) * duration();
    const cue = nearestOutlook(at); const text = cue ? toneDescription(cue) : state.toneAnalyzed || state.tone.length
      ? "Silence · neutral 50 (excluded from team average)" : "No speech estimate in this window";
    $("toneHint").textContent = text; $("toneReadout").textContent = text;
  });
  $("toneMarkers").addEventListener("pointerleave", () => { $("toneHint").textContent = "0–100 · 60s rolling average · silence returns to 50 · click to seek"; });
  $("toneMarkers").addEventListener("click", e => {
    const rect = e.currentTarget.getBoundingClientRect(); if (rect.width > 0) seekMedia(clamp((e.clientX - rect.left) / rect.width, 0, 1) * duration());
  });
  $("toneMarkers").addEventListener("keydown", e => {
    if (["ArrowLeft", "ArrowRight", "Home", "End"].includes(e.key)) {
      e.preventDefault(); seekMedia(e.key === "Home" ? 0 : e.key === "End" ? duration() : master().currentTime + (e.key === "ArrowLeft" ? -5 : 5));
    }
  });
  $("goldMarkers").addEventListener("click", e => {
    if (e.detail === 0) return; // Keyboard users seek with the arrow keys.
    const r = e.currentTarget.getBoundingClientRect();
    if (r.width > 0) seekMedia(clamp((e.clientX - r.left) / r.width, 0, 1) * duration());
  });
  $("goldMarkers").addEventListener("pointermove", e => {
    const r = e.currentTarget.getBoundingClientRect(), cue = goldAt(clamp((e.clientX - r.left) / Math.max(1, r.width), 0, 1) * duration());
    e.currentTarget.title = cue ? `${time(cue.gameTime)} game time · allied gold advantage ${goldText(cue.advantage)} · click to seek` : state.goldStatus;
  });
  $("goldMarkers").addEventListener("keydown", e => {
    if (e.key === "ArrowLeft" || e.key === "ArrowRight") { e.preventDefault(); seekMedia(master().currentTime + (e.key === "ArrowLeft" ? -5 : 5)); }
  });
  $("play").addEventListener("click", togglePlay);
  $("stage").addEventListener("dblclick", e => { if (!e.target.closest("#timelineOverlay,#clipPanel")) post({ type: "fullscreen" }); });
  video.addEventListener("click", togglePlay);
  $("back").addEventListener("click", () => seekMedia(master().currentTime - 10));
  $("forward").addEventListener("click", () => seekMedia(master().currentTime + 10));
  $("seek").addEventListener("input", () => seekMedia(Number($("seek").value) / 1000 * duration()));
  $("speed").addEventListener("change", () => {
    state.rate = Number($("speed").value);
    video.playbackRate = audio.playbackRate = state.rate;
    syncAudio(true); savePlayerPreferences();
  });
  $("volume").addEventListener("input", () => { state.volume = Number($("volume").value); state.muted = false; setVolume(); savePlayerPreferences(); });
  $("mute").addEventListener("click", () => { state.muted = !state.muted; setVolume(); savePlayerPreferences(); });
  $("comms").addEventListener("click", () => { state.captions = !state.captions; $("comms").setAttribute("aria-pressed", String(state.captions)); renderCaptions(true); savePlayerPreferences(); });
  $("fightListToggle").addEventListener("click", () => {
    const open = $("fightList").hidden;
    $("fightList").hidden = !open;
    $("fightListToggle").setAttribute("aria-expanded", String(open));
    if (open) {
      closeTakenList(); closeObjectiveList();
      ($("fightList").querySelector("[aria-current='true']") || $("fightList").querySelector("button"))?.focus();
    }
  });
  document.addEventListener("click", e => {
    if (!e.target.closest("#timelinePicker,#timelineSettings")) closeTimelinePicker();
    if (!e.target.closest("#toneDetails,#toneToggle,.tone-segment")) closeToneDetails();
    if (!e.target.closest("#fightList,#fightListToggle,#fightTooltip")) closeFightList();
    if (!e.target.closest(".fight-marker,.fight-entry,#fightListToggle,#fightTooltip")) hideFightTooltip();
    if (!e.target.closest("#objectiveList,#objectiveListToggle,.objective-marker")) closeObjectiveList();
    if (!e.target.closest("#takenList,#takenListToggle,.taken-marker")) closeTakenList();
  });
  $("objectiveListToggle").addEventListener("click", () => {
    const open = $("objectiveList").hidden;
    for (const entry of $("objectiveList").querySelectorAll("[data-objective]")) entry.hidden = false;
    const heading = $("objectiveList").querySelector(".fight-list-heading");
    if (heading) heading.textContent = "Calls · recording time · click to jump";
    for (const marker of $("objectiveMarkers").querySelectorAll("[aria-expanded]")) marker.setAttribute("aria-expanded", "false");
    if (open) {
      closeTakenList(); closeFightList(); hideFightTooltip();
    }
    $("objectiveList").hidden = !open;
    $("objectiveListToggle").setAttribute("aria-expanded", String(open));
    if (open) ($("objectiveList").querySelector("[aria-current='true']") || $("objectiveList").querySelector("button"))?.focus();
  });
  $("takenListToggle").addEventListener("click", () => {
    const open = $("takenList").hidden;
    for (const entry of $("takenList").querySelectorAll("[data-taken]")) entry.hidden = false;
    if (open) { closeFightList(); hideFightTooltip(); closeObjectiveList(); }
    $("takenList").hidden = !open; $("takenListToggle").setAttribute("aria-expanded", String(open));
    if (open) ($("takenList").querySelector("[aria-current='true']") || $("takenList").querySelector("button"))?.focus();
  });
  $("fightList").addEventListener("scroll", hideFightTooltip);
  $("toneToggle").addEventListener("click", () => {
    const open = $("toneDetails").hidden;
    if (open) { closeFightList(); hideFightTooltip(); closeObjectiveList(); closeTakenList(); }
    $("toneDetails").hidden = !open; $("toneToggle").setAttribute("aria-expanded", String(open));
  });
  $("fightTooltip").addEventListener("pointerenter", () => {
    if (state.fightHoverTimer !== null) clearTimeout(state.fightHoverTimer);
    state.fightHoverTimer = null;
  });
  $("fightTooltip").addEventListener("pointerleave", scheduleFightTooltipHide);
  $("fullscreen").addEventListener("click", () => post({ type: "fullscreen" }));
  document.addEventListener("keydown", e => {
    if (e.key === "Escape") {
      if (!$("clipPanel").hidden) { $("clipPanel").hidden = true; $("clipToggle").focus(); return; }
      if (!$("timelineOverlay").hidden && $("timelinePicker").hidden) { toggleTimelines(false); return; }
      if (!$("timelinePicker").hidden) { closeTimelinePicker(); $("timelineSettings").focus(); }
      else if (!$("toneDetails").hidden) { closeToneDetails(); $("toneToggle").focus(); }
      else if (!$("takenList").hidden) closeTakenList(true);
      else if (!$("objectiveList").hidden) closeObjectiveList(true);
      else if (!$("fightTooltip").hidden) hideFightTooltip();
      else if (!$("fightList").hidden) closeFightList(true);
      else if (state.fullscreen) post({ type: "fullscreen" });
      return;
    }
    if (!e.target.closest("input,select,textarea") && e.code === "KeyT") { e.preventDefault(); toggleTimelines(); return; }
    if (e.target.closest("input,select,button,#toneMarkers")) return;
    if (e.code === "Space") { e.preventDefault(); togglePlay(); }
    else if (e.key === "ArrowLeft") { e.preventDefault(); seekMedia(master().currentTime - 5); }
    else if (e.key === "ArrowRight") { e.preventDefault(); seekMedia(master().currentTime + 5); }
    else if (e.code === "KeyF") post({ type: "fullscreen" });
  });
  document.addEventListener("visibilitychange", () => { if (document.hidden && !state.movingHost) { hideFightTooltip(); pause(); } });
  window.addEventListener("resize", () => { hideFightTooltip(); renderFightTimeline(); renderObjectiveTimeline(); highlightObjectiveCall(); renderTakenTimeline(); highlightTaken(); renderToneTimeline(); highlightTone(); renderCaptions(true); });
  new ResizeObserver(() => renderGoldTimeline()).observe($("goldMarkers"));
  new ResizeObserver(() => { renderToneTimeline(); highlightTone(); }).observe($("toneMarkers"));
  new ResizeObserver(() => { renderTakenTimeline(); highlightTaken(); }).observe($("takenMarkers"));
  new ResizeObserver(() => renderFightTimeline()).observe($("fightMarkers"));
  new ResizeObserver(() => { renderObjectiveTimeline(); highlightObjectiveCall(); }).observe($("objectiveMarkers"));
  for (const element of [video, audio]) {
    element.addEventListener("loadeddata", () => { if (element === master()) state.loading = false; controls(); renderCaptions(true); });
    element.addEventListener("loadedmetadata", () => {
      if (element === master() && state.pendingSeek !== null) seekMedia(state.pendingSeek);
      syncAudio(element === master()); renderFightTimeline(); controls(); renderCaptions(true);
    });
    element.addEventListener("durationchange", () => { if (element === master()) { renderFightTimeline(); controls(); } });
    element.addEventListener("timeupdate", () => {
      if (element === master()) controls();
      // The WAV clock drives speech, including audio readiness changes while
      // the video is paused. Do not wait for a video timeupdate to repaint it.
      if (element === audio || !state.media?.audio) renderCaptions();
    });
    element.addEventListener("seeking", () => {
      holdPlayback();
      if (element === video && state.media?.audio) state.alignAudio = true;
      syncAudio(); renderCaptions(true);
    });
    element.addEventListener("seeked", () => {
      syncAudio(); renderCaptions(true); controls();
    });
    element.addEventListener("waiting", () => {
      if (element === master() || (element === audio && state.media?.video &&
          video.currentTime - totalAudioOffset() >= 0 &&
          (!finite(audio.duration) || video.currentTime - totalAudioOffset() < audio.duration))) {
        holdPlayback();
        state.alignAudio = Boolean(state.media?.video && state.media?.audio);
      }
      if (element === video) state.buffering = true;
      else state.audioBuffering = true;
      controls(); renderCaptions(true);
    });
    element.addEventListener("canplay", () => {
      if (element === master()) state.loading = false;
      if (element === video) state.buffering = false;
      else state.audioBuffering = false;
      syncAudio(); controls(); renderCaptions(true);
    });
    element.addEventListener("playing", () => {
      if (!hasMedia() || !state.playing) {
        if (!element.paused) element.pause();
        controls(); return;
      }
      if (element === video) state.buffering = false;
      else state.audioBuffering = false;
      syncAudio(); controls();
    });
    element.addEventListener("ended", () => { if (element === master()) pause(); else syncAudio(); });
    element.addEventListener("error", () => {
      if (!element.getAttribute("src") || !hasMedia()) return;
      state.loading = false; state.mediaFailed = true; pause();
      if (element === audio) {
        state.audioBlocked = true;
      }
      status(element === video ? "Could not decode this video. Check that the MP4 recording is complete." : "Could not play the saved voice audio.", true);
      post({ type: "error", message: `${element === video ? "Video" : "Audio"} media error ${element.error?.code || "unknown"}` });
    });
  }
  window.chrome?.webview?.addEventListener("message", e => receive(e.data));
  clear("Select a recording to play its video.");
  post({ type: "ready" });
})();
