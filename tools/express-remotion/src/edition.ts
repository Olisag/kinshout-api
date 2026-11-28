export interface ExpressStory {
  id: string;
  category: string;
  categoryLabel: string;
  headline: string;
  narration: string;
  phrases: string[];
  credit: string;
  clip: string | null;
  audio: string | null;
  durationSeconds: number;
  originalSeconds?: number;
  originalClip?: string | null;
}

export interface ExpressEdition {
  windowHours: number;
  widened: boolean;
  intro: string;
  conclusion: string;
  introPhrases: string[];
  conclusionPhrases: string[];
  introAudio: string | null;
  outroAudio: string | null;
  introDurationSeconds: number;
  outroDurationSeconds: number;
  stories: ExpressStory[];
}
