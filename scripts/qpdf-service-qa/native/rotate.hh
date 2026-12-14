#pragma once

// Diagnostic-only: no app call sites, filenames, or persistent model/session state.
int rotate_fixture(int input_fd, int output_fd, int page, int delta) noexcept;
