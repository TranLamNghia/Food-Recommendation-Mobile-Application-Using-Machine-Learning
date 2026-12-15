# ML Service — FastAPI, the internal endpoints of API_SPECIFICATION.md §8
#
# Build context is the REPOSITORY ROOT, not `ml/`:
#
#     docker build -f ml/Dockerfile -t nutrition-ml .
#
# That is not a style choice. This service cannot be packaged from `ml/`
# alone, because it reaches outside that folder in three places:
#
#     ml/core/db.py:16              imports `_env` from tools/
#     tools/run/run_ml_service.py  IS the launcher, and lives outside ml/
#     requirements.txt         sits at the repository root
#
# Point a platform's "root directory" at `ml/` and the container starts,
# fails to import, and dies -- which at least is loud. Set the root to the
# repository and name this file as the Dockerfile instead.

FROM python:3.11-slim AS runtime

# Keeps the image small and the logs honest: no .pyc files to write, and
# stdout unbuffered so a crash during start-up is actually visible in the
# platform's log viewer rather than lost in a buffer.
ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1

WORKDIR /app

# Dependencies on their own layer, before the source: editing a scorer then
# costs a copy, not a rebuild of scikit-learn.
COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt

# Only what this service runs. `mobile/`, `backend/`, `docs/` and the data
# files are deliberately left out -- they would add weight for nothing.
COPY ml/ ml/
COPY tools/ tools/

# THE MODEL. `ml_models.artifact_path` in the database holds a path, not a
# model, and `ml/steps/serve.py` resolves it against this directory. The file is
# copied by `COPY ml/` above; this comment exists because the day somebody
# trims that line to save space is the day every call starts answering 503
# and nothing says why -- the backend degrades to rule-based scoring in
# silence, by design.

# A default for running this image by hand. On a platform, `PORT` is
# assigned at start time and `tools/run/run_ml_service.py` reads it.
ENV PORT=8000
EXPOSE 8000

# No secret has a value here. `ML_INTERNAL_KEY` and the four `MYSQL_*`
# variables are set by the platform at run time: a key baked into an image
# is published with it, and the image outlives the deployment.
#
# The launcher binds 0.0.0.0 when it sees `PORT`, which is what a container
# needs and what this machine must not do.
ENTRYPOINT ["python", "tools/run/run_ml_service.py"]
