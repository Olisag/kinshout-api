import React from "react";
import { Composition } from "remotion";

import editionJson from "../public/edition.json";
import { ExpressFilm, totalFrames } from "./Express";
import type { ExpressEdition } from "./edition";

const edition = editionJson as ExpressEdition;

export const RemotionRoot: React.FC = () => {
  return (
    <Composition
      id="Express"
      component={ExpressFilm}
      durationInFrames={totalFrames(edition)}
      fps={30}
      width={720}
      height={1280}
      defaultProps={{ edition }}
    />
  );
};
