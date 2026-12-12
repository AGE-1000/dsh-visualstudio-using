import { createVsTools } from './vs.js';
import { createSolutionTools } from './solution.js';
import { createDebugTools } from './debug.js';
import { createBreakpointTools } from './breakpoint.js';
import { createInspectTools } from './inspect.js';
import { createOutputTools } from './output.js';
import { createMetricsTools } from './metrics.js';
import { createAutoDebugTools } from './autodebug.js';
import { createGpuTools } from './gpu.js';
import { createHotspotTools } from './hotspots.js';
import { createFrameTools } from './frame.js';
import { createProfilerTools } from './profiler.js';

export function createAllTools(deps) {
  return [].concat(
    createVsTools(deps),
    createSolutionTools(deps),
    createDebugTools(deps),
    createBreakpointTools(deps),
    createInspectTools(deps),
    createOutputTools(deps),
    createMetricsTools(deps),
    createAutoDebugTools(deps),
    createGpuTools(deps),
    createHotspotTools(deps),
    createFrameTools(deps),
    createProfilerTools(deps)
  );
}