import React from "react";
import {
  AbsoluteFill,
  Audio,
  Img,
  OffthreadVideo,
  Sequence,
  staticFile,
  useCurrentFrame,
  useVideoConfig,
} from "remotion";
import { loadFont } from "@remotion/google-fonts/RedditSans";

import type { ExpressEdition, ExpressStory } from "./edition";

const { fontFamily } = loadFont("normal", {
  weights: ["500", "700", "800"],
  subsets: ["latin"],
});

const navy = "#1A1A1B";
const blue = "#0048f8";
const red = "#f80010";
const fps = 30;

export function totalFrames(edition: ExpressEdition): number {
  const intro = Math.round(seconds(edition.introDurationSeconds, edition.intro) * fps);
  const outro = Math.round(seconds(edition.outroDurationSeconds, edition.conclusion) * fps);
  const stories = edition.stories.reduce(
    (total, story) => total + storyFrames(story),
    0,
  );
  return Math.max(1, intro + stories + outro);
}

function storyFrames(story: ExpressStory): number {
  return Math.round((seconds(story.durationSeconds, story.narration) + (story.originalSeconds ?? 0)) * fps);
}

function seconds(stored: number, text: string): number {
  if (stored > 0) return stored;
  const words = text.split(/\s+/).filter(Boolean).length;
  return Math.min(16, Math.max(3, words / 2.15));
}

export const ExpressFilm: React.FC<{ edition: ExpressEdition }> = ({ edition }) => {
  const stories = edition.stories;
  const opening = stories[0]?.clip;
  const closing = stories[stories.length - 1]?.clip;
  let cursor = 0;
  const introFrames = Math.round(seconds(edition.introDurationSeconds, edition.intro) * fps);
  const segments: React.ReactNode[] = [
    <Sequence key="intro" from={cursor} durationInFrames={introFrames}>
      <Card
        clip={opening}
        kicker={edition.widened ? `Depuis ${edition.windowHours} heures` : "Aujourd'hui"}
        title="Kinoiserie"
        phrases={edition.introPhrases}
        audio={edition.introAudio}
      />
    </Sequence>,
  ];
  cursor += introFrames;

  stories.forEach((story, index) => {
    const frames = storyFrames(story);
    segments.push(
      <Sequence key={story.id} from={cursor} durationInFrames={frames}>
        <Story story={story} index={index} total={stories.length} />
      </Sequence>,
    );
    cursor += frames;
  });

  const outroFrames = Math.round(seconds(edition.outroDurationSeconds, edition.conclusion) * fps);
  segments.push(
    <Sequence key="outro" from={cursor} durationInFrames={outroFrames}>
      <Card
        clip={closing}
        kicker="Kinoiserie.com"
        title="À demain"
        phrases={edition.conclusionPhrases}
        audio={edition.outroAudio}
      />
    </Sequence>,
  );

  return <AbsoluteFill style={{ backgroundColor: navy, fontFamily }}>{segments}</AbsoluteFill>;
};

const Story: React.FC<{ story: ExpressStory; index: number; total: number }> = ({
  story,
  index,
  total,
}) => {
  const frame = useCurrentFrame();
  const narrationFrames = Math.round(seconds(story.durationSeconds, story.narration) * fps);
  const originalFrames = Math.round((story.originalSeconds ?? 0) * fps);
  const hearingOriginal = originalFrames > 0 && frame >= narrationFrames;
  return (
    <AbsoluteFill>
      <Sequence durationInFrames={narrationFrames}>
        <Clip src={story.clip} />
        {story.audio ? <Audio src={staticFile(story.audio)} /> : null}
      </Sequence>
      {originalFrames > 0 && story.originalClip ? (
        <Sequence from={narrationFrames} durationInFrames={originalFrames}>
          <Clip src={story.originalClip} muted={false} />
        </Sequence>
      ) : null}
      <Shade />
      <Brand />
      <AbsoluteFill style={{ justifyContent: "flex-end", padding: "0 48px 150px" }}>
        <div
          style={{
            alignSelf: "flex-start",
            backgroundColor: blue,
            color: "white",
            fontWeight: 700,
            fontSize: 26,
            letterSpacing: 1.4,
            textTransform: "uppercase",
            padding: "8px 16px",
            marginBottom: 18,
          }}
        >
          {story.categoryLabel}
        </div>
        <div
          style={{
            color: "white",
            fontWeight: 800,
            fontSize: 54,
            lineHeight: 1.08,
            textShadow: "0 2px 16px rgba(0,0,0,0.45)",
          }}
        >
          {story.headline}
        </div>
        {hearingOriginal ? null : <PhraseLine phrases={story.phrases} />}
        <div
          style={{
            marginTop: 22,
            color: "white",
            fontSize: 24,
            fontWeight: 500,
            opacity: 0.92,
          }}
        >
          {story.credit}
          <span style={{ color: red }}> · </span>
          {index + 1}/{total}
        </div>
      </AbsoluteFill>
    </AbsoluteFill>
  );
};

const Card: React.FC<{
  clip: string | null | undefined;
  kicker: string;
  title: string;
  phrases: string[];
  audio: string | null;
}> = ({ clip, kicker, title, phrases, audio }) => {
  return (
    <AbsoluteFill>
      <Clip src={clip ?? null} />
      <AbsoluteFill style={{ backgroundColor: "rgba(26,26,27,0.72)" }} />
      <Brand />
      <AbsoluteFill style={{ justifyContent: "center", padding: "0 56px" }}>
        <div style={{ color: red, fontWeight: 700, fontSize: 28, letterSpacing: 2, textTransform: "uppercase" }}>
          {kicker}
        </div>
        <div style={{ color: "white", fontWeight: 800, fontSize: 108, lineHeight: 0.95, marginTop: 12 }}>
          {title}
        </div>
        <PhraseLine phrases={phrases} large />
      </AbsoluteFill>
      {audio ? <Audio src={staticFile(audio)} /> : null}
    </AbsoluteFill>
  );
};

const Clip: React.FC<{ src: string | null; muted?: boolean }> = ({ src, muted = true }) => {
  if (!src) return <AbsoluteFill style={{ backgroundColor: navy }} />;
  return (
    <AbsoluteFill>
      <OffthreadVideo src={staticFile(src)} muted={muted} style={{ width: "100%", height: "100%", objectFit: "cover" }} />
    </AbsoluteFill>
  );
};

const Shade: React.FC = () => (
  <AbsoluteFill
    style={{
      background: "linear-gradient(180deg, rgba(26,26,27,0.35) 0%, rgba(26,26,27,0.05) 32%, rgba(26,26,27,0.88) 100%)",
    }}
  />
);

const Brand: React.FC = () => (
  <AbsoluteFill style={{ padding: "42px 40px", flexDirection: "row", justifyContent: "space-between", alignItems: "flex-start" }}>
    <div style={{ display: "flex", alignItems: "center", gap: 12 }}>
      <div style={{ width: 18, height: 18, backgroundColor: red }} />
      <div style={{ color: "white", fontWeight: 800, fontSize: 28, letterSpacing: 0.4 }}>Kinoiserie</div>
    </div>
    <div style={{ display: "flex", alignItems: "center", gap: 10 }}>
      <Img src={staticFile("logo.png")} style={{ width: 34, height: 34 }} />
      <div style={{ color: "white", fontWeight: 500, fontSize: 22 }}>kinoiserie.com</div>
    </div>
  </AbsoluteFill>
);

const PhraseLine: React.FC<{ phrases: string[]; large?: boolean }> = ({ phrases, large }) => {
  const frame = useCurrentFrame();
  const { durationInFrames } = useVideoConfig();
  const lines = phrases.length > 0 ? phrases : [""];
  const index = Math.min(lines.length - 1, Math.floor((frame / Math.max(1, durationInFrames)) * lines.length));
  return (
    <div
      style={{
        marginTop: large ? 36 : 28,
        alignSelf: "flex-start",
        maxWidth: 620,
        backgroundColor: navy,
        color: "white",
        fontWeight: 700,
        fontSize: large ? 40 : 34,
        lineHeight: 1.25,
        padding: "14px 18px",
        borderLeft: `8px solid ${red}`,
      }}
    >
      {lines[index]}
    </div>
  );
};
