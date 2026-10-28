import { createContext, useContext } from "react";

/**
 * The runtime version from `/app-config.json` wins; the build-time value is the default so pages
 * that render without it (config could not be loaded) still show the version of this build.
 */
export const ReleaseVersionContext = createContext<string>(__BUILD_VERSION__);

export function useReleaseVersion(): string {
  return useContext(ReleaseVersionContext);
}
