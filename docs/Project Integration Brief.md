
# Voice-enabled AI Agent — Project Integration Brief

## 1. Project Context

We are developing a food recommendation mobile application with the following technology stack:

- **Mobile client:** Flutter
- **Backend:** ASP.NET Core Web API (.NET)
- **AI provider:** Google Vertex AI (Gemini models only)
- **Database:** Existing application database
- **Recommendation engine:** Existing ML recommendation component

The ML recommendation engine is the core contribution of this graduation project.

The AI component is an additional intelligent interaction layer. It must not replace the ML recommendation engine or become the primary decision-making system for food recommendations.

### Main objective

Build a voice-enabled AI Agent that allows users to interact with application features through natural language instead of manually navigating the UI.

Example commands:

- "Món ăn sáng nay ngon đấy, đánh giá 4 sao nhé."
- "Cho tôi xem những món ăn tôi đã thích."
- "Tối nay tôi nên ăn gì?"
- "Tại sao hôm nay ứng dụng đề xuất món này?"
- "Tôi bị dị ứng tôm, đừng đề xuất món có tôm nữa."

The AI should understand the user's intention, select an appropriate predefined function, and let the backend execute the corresponding business operation.

---

## 2. Confirmed Interaction Model: Push-to-talk

We have selected **Option A — Push-to-talk**.

Expected interaction:

1. User presses the microphone button.
2. Flutter starts recording audio.
3. User speaks a command.
4. User releases the button or finishes recording.
5. Flutter uploads the audio to the .NET backend.
6. Backend processes the request using Vertex AI.
7. Gemini identifies the user's intent and may return a Function Call.
8. Backend validates and executes the requested operation.
9. Flutter receives a structured response and displays the result.

This is a request/response architecture.

### Explicitly excluded from the initial scope

- Gemini Live API.
- Continuous audio streaming.
- WebSocket-based voice communication.
- Real-time interruption and turn-taking.
- Multi-agent architecture.
- Long-term conversational memory.
- Complex autonomous agent loops.

The goal is a simple, predictable voice command workflow.

---

## 3. Proposed Architecture

```text
Flutter Mobile App
    |
    | Push-to-talk
    | Record audio
    |
    | HTTPS multipart/form-data
    v
ASP.NET Core Backend
    |
    | Authentication
    | Audio validation
    | Build AI context
    |
    v
Google Vertex AI - Gemini
    |
    | Audio understanding / Transcription
    | Intent recognition
    | Function Calling
    |
    v
.NET Function Executor
    |
    | Validate function arguments
    | Check permissions
    | Execute existing application services
    |
    +---------------------+
    |          |          |
    v          v          v
  Food API   ML API    Profile API
    |          |          |
    +----------+----------+
               |
               v
          Database
               |
               v
        Structured result
               |
               v
          Flutter UI
```

### Architectural principles

1. Flutter must not contain Vertex AI Service Account credentials.
2. Flutter communicates with the .NET backend, not directly with Vertex AI.
3. Backend remains responsible for authentication, authorization, validation and database operations.
4. Gemini must not access the database directly.
5. Function Calling only describes which operation the model wants to invoke. The backend is responsible for executing it.
6. Reuse existing business services and APIs whenever possible. Do not duplicate existing CRUD or recommendation logic.

---

## 4. Audio Processing Strategy

Two approaches are under consideration.

### Approach A — Audio directly into Gemini

```text
Audio
  |
  v
Gemini Audio Understanding
  |
  v
Intent Recognition + Function Calling
  |
  v
.NET Function Executor
```

Advantages:
- Fewer integration components.
- Potentially fewer model requests.
- Simpler request pipeline.

Potential limitation:
- Need to verify whether the selected Vertex AI model supports the required combination of audio input and Function Calling.

### Approach B — Transcription followed by Function Calling

```text
Audio
  |
  v
Gemini Transcription
  |
  v
Recognized Vietnamese text
  |
  v
Gemini Flash + Function Calling
  |
  v
.NET Function Executor
```

Advantages:
- Easier debugging.
- Easier to inspect transcription errors separately from intent recognition errors.
- More flexible model selection.

Disadvantages:
- Additional model request.
- Potentially higher latency and cost.

### Current preference

Start with Approach B for the initial Proof of Concept because it is easier to debug.

After the basic workflow works correctly, evaluate Approach A to reduce the number of processing steps.

Both approaches must use Google Vertex AI, not the Google AI Studio API.

Before implementation, verify the current model availability, supported audio formats, Vietnamese recognition quality, Function Calling compatibility, regional availability and pricing.

---

## 5. Backend API Design

Proposed AI endpoints:

| Method | Endpoint | Responsibility |
|---|---|---|
| POST | `/api/ai/voice-command` | Receive audio and process voice commands |
| POST | `/api/ai/text-command` | Process text commands for testing and debugging |

The text endpoint is useful during development because it allows testing AI intent recognition without recording audio repeatedly.

### Example audio request

```http
POST /api/ai/voice-command
Authorization: Bearer <access_token>
Content-Type: multipart/form-data

audio: command.m4a
```

### Example successful response

```json
{
  "success": true,
  "intent": "rate_food",
  "message": "Đã đánh giá Phở bò 4/5 sao.",
  "requires_confirmation": false,
  "data": {
    "food_id": "food_123",
    "rating": 4
  }
}
```

### Example ambiguous request response

```json
{
  "success": true,
  "intent": "rate_food",
  "message": "Bạn muốn đánh giá Phở bò hay Phở gà?",
  "requires_confirmation": true,
  "data": null
}
```

Flutter should receive a consistent response format and should not need to understand Gemini's internal Function Calling structure.

---

## 6. Initial Function Calling Scope

Do not expose every application API to Gemini.

Start with a small, predefined set of functions.

| Function | Responsibility | Risk |
|---|---|---|
| `get_recent_meals` | Retrieve user's recent meals | Low |
| `rate_food` | Rate a consumed food | Medium |
| `submit_food_feedback` | Like/dislike a food | Medium |
| `get_recommendations` | Retrieve ML recommendations | Low |
| `get_food_details` | Retrieve food information | Low |
| `update_allergy_profile` | Update allergy information | High |

### Example Function Declaration

```json
{
  "name": "rate_food",
  "description": "Rate a food the authenticated user has eaten.",
  "parameters": {
    "type": "OBJECT",
    "properties": {
      "food_id": {
        "type": "STRING",
        "description": "ID of a food from the user's meal history."
      },
      "rating": {
        "type": "INTEGER",
        "description": "Rating from 1 to 5."
      }
    },
    "required": ["food_id", "rating"]
  }
}
```

### Important identity and validation rules

- Never trust a `user_id` returned by Gemini.
- Obtain the authenticated user's identity from the access token.
- Never allow Gemini to invent food IDs.
- Provide relevant application context so the model can identify actual foods.
- Backend must verify that the food belongs to the authenticated user's accessible data.
- Validate every function argument before execution.
- Prevent duplicate writes when requests are retried.
- Limit the number of Function Calling rounds per request.

If multiple foods match the user's description, the AI should ask a clarification question instead of guessing.

---

## 7. Safety and Permission Boundaries

The AI Agent must operate within a predefined permission boundary.

### Operations that can generally execute immediately

- Retrieve food details.
- Retrieve recent meals.
- Retrieve ML recommendations.
- Rate a clearly identified consumed food.
- Submit a like/dislike action for a clearly identified food.

### Operations that should require confirmation or additional validation

- Change allergy information.
- Change health-related profile information.
- Change dietary goals.
- Delete data.
- Perform irreversible operations.

### Mandatory backend enforcement

System Instructions and AI Rules are behavioral guidance, not security controls.

The backend must independently enforce:

- Authentication.
- Authorization.
- User data ownership.
- Valid function arguments.
- Valid rating ranges.
- Allergy and dietary restrictions.
- Operation-specific confirmation requirements.

A Function Call from Gemini is never proof that the user has authorized the operation.

---

## 8. UI Interaction Boundary

The Agent is primarily intended to invoke application capabilities through predefined functions.

It should not automatically receive unrestricted access to the Flutter UI.

Examples of UI-only requests:

- "Đổi giao diện sang chế độ tối."
- "Chuyển sang tab lịch sử."
- "Mở trang cài đặt."

These operations do not necessarily require a backend endpoint.

Potential future solution:

- Define a separate allowlist of safe UI actions.
- Flutter exposes a small set of explicitly supported UI capabilities.
- The Agent can request one of those actions.
- Flutter validates and executes the action locally.

Do not implement arbitrary widget-tree manipulation, screen-coordinate clicking or unrestricted UI automation.

The initial MVP should prioritize backend-backed functions. UI-only actions can be considered separately after inspecting the current Flutter architecture.

---

## 9. System Instructions and Rules

Keep AI instructions on the backend rather than hardcoding them into Flutter.

Suggested organization:

```text
AI/
├── Services/
│   ├── VoiceCommandService.cs
│   ├── GeminiService.cs
│   └── FunctionExecutor.cs
│
├── Functions/
│   ├── FoodFunctions.cs
│   ├── RecommendationFunctions.cs
│   └── ProfileFunctions.cs
│
├── Rules/
│   ├── global-rules.txt
│   ├── food-rules.txt
│   ├── recommendation-rules.txt
│   └── profile-rules.txt
│
└── DTOs/
    ├── VoiceCommandResponse.cs
    └── FunctionCallRequest.cs
```

Three rule categories:

1. Global Rules:
   - Communicate in Vietnamese.
   - Be concise and clear.
   - Do not fabricate application data.
   - Do not provide medical diagnoses.
   - Do not claim an operation succeeded before backend confirmation.

2. User Context:
   - User goals.
   - Allergies.
   - Dietary preferences.
   - Relevant recent meal history.

3. Task Rules:
   - Food rating rules.
   - Recommendation rules.
   - Food scanning rules.
   - Profile update rules.

Avoid sending unnecessary personal information to Gemini.

---

## 10. Relationship with the ML Recommendation Engine

This is a critical part of the graduation project.

The AI Agent must complement the ML system, not replace it.

Expected workflow:

```text
User gives voice command
        |
        v
Gemini understands intent
        |
        v
.NET executes the appropriate function
        |
        +-------------------------+
        |                         |
        v                         v
   Submit feedback          Get recommendations
        |                         |
        v                         v
    Database                 ML Engine
        |                         |
        v                         v
 Update user behavior       Rank food items
        |                         |
        +------------+------------+
                     |
                     v
               Application
```

Example:

User: "Món phở sáng nay ngon đấy, đánh giá 4 sao nhé."

1. Gemini identifies the `rate_food` intent.
2. Backend resolves the actual food from the user's meal history.
3. Backend validates and stores the rating.
4. Feedback becomes available to the ML recommendation pipeline.
5. Future recommendations may reflect the user's updated preferences.

The AI should not directly manipulate ML weights, ranking scores or recommendation model parameters.

The ML engine remains responsible for learning user preferences and ranking food items.

---

## 11. Technology Suggestions

| Layer | Suggested technology |
|---|---|
| Audio recording | Flutter `record` |
| HTTP upload | Flutter `dio` or `http` |
| Backend | ASP.NET Core Web API |
| AI | Vertex AI Gemini |
| Authentication | Existing authentication system |
| Cloud credentials | Cloud Run Service Account / ADC |
| Database | Existing project database |
| Optional audio playback | Flutter `just_audio` or a suitable TTS solution |

Do not introduce additional frameworks or agent orchestration libraries unless the existing project architecture genuinely requires them.

---

## 12. Estimated Implementation Effort

Previous preliminary estimate, assuming the existing Flutter app, .NET backend, authentication and business APIs are functional:

| Task | Estimated effort |
|---|---:|
| Flutter audio recording and upload | 0.5–1 day |
| Backend audio endpoint and validation | 0.5 day |
| Vertex AI integration | 0.5–1 day |
| Vietnamese transcription | 0.5–1 day |
| Gemini Function Calling | 1–1.5 days |
| Function Executor and Rules | 1–2 days |
| Existing database and ML integration | 0.5–1 day |
| Testing and error handling | 1–2 days |

Estimated total: **5–8 working days for a basic MVP**.

This is a preliminary estimate, not a guaranteed schedule. It depends on the existing codebase, authentication, deployment configuration, audio compatibility and model availability.

---

## 13. Implementation Priorities

### Phase 1 — Proof of Concept

Goal: Prove that Flutter can record audio and the backend can obtain accurate Vietnamese text through Vertex AI.

Do not connect the database yet.

Success criteria:
- Flutter records audio.
- Backend receives the file.
- Vertex AI processes it.
- Backend returns recognized Vietnamese text.

### Phase 2 — Function Calling

Implement only:

- `get_recent_meals`
- `rate_food`

Success criteria:
- Gemini correctly recognizes the intended operation.
- Function arguments follow the expected schema.
- Backend can execute the corresponding operation.

### Phase 3 — Safety and Business Integration

- Validate food ownership.
- Validate rating.
- Handle ambiguous food references.
- Add confirmation flow where necessary.
- Save feedback to the database.

### Phase 4 — ML Integration

Add:

- `submit_food_feedback`
- `get_recommendations`
- `get_food_details`

Verify that feedback can flow into the existing ML recommendation pipeline.

### Phase 5 — Optional Enhancements

Only after the MVP works:

- Text-to-speech responses.
- Additional profile functions.
- Food photo scanning.
- Safe local UI actions.
- Gemini Live, if a genuine product requirement emerges.

---

## 14. Instructions for the Coding Agent

You are being asked to analyze an existing codebase and propose an integration plan.

**Do not immediately implement the proposed architecture.**

First inspect the actual repository and identify:

1. Existing Flutter application structure.
2. Existing audio recording or microphone-related packages, if any.
3. Current .NET backend architecture.
4. Existing authentication and authorization implementation.
5. Existing food, meal history, rating and feedback APIs.
6. Existing ML recommendation integration.
7. Current Google Cloud / Vertex AI configuration, if any.
8. Existing DTOs, service interfaces, dependency injection and error handling conventions.
9. Current deployment environment and credential management.

Then compare the proposed architecture with the existing implementation.

### Required output

Please provide:

**A. Current Architecture Assessment**
- Relevant Flutter modules.
- Relevant .NET controllers and services.
- Existing APIs that can be reused.
- Missing components.

**B. Integration Architecture**
- A recommended architecture based on the actual codebase.
- Request/response data flow.
- Which components should live in Flutter and which should live in .NET.
- How Vertex AI should be authenticated.

**C. Function Mapping**
- Map each proposed Function Calling function to existing backend services or APIs.
- Identify functions that need to be created.
- Identify any existing functionality that should not be duplicated.

**D. Audio Processing Recommendation**
- Compare direct Gemini audio input with transcription followed by Function Calling.
- Verify compatibility with currently available Vertex AI models.
- Recommend the simplest viable approach for Vietnamese voice commands.

**E. Implementation Plan**
- Break the work into small milestones.
- Identify dependencies and potential blockers.
- Estimate effort based on the actual repository rather than the generic estimate above.

**F. Risks**
- Audio format compatibility.
- Vietnamese speech recognition accuracy.
- Ambiguous food references.
- Function Calling reliability.
- Security and authorization.
- API costs and latency.
- Duplicate operations and retry behavior.

### Important constraints

- Preserve the existing project architecture where reasonable.
- Avoid unnecessary refactoring.
- Do not introduce Gemini Live or WebSocket in the initial implementation.
- Do not expose Google Cloud credentials in Flutter.
- Do not let Gemini directly access the database.
- Do not bypass existing backend business rules.
- Do not replace the ML recommendation engine with AI-generated recommendations.
- Do not invent existing API endpoints or assume functionality that has not been verified in the repository.
- Clearly distinguish existing code, proposed new code and optional enhancements.

**Final objective:** Deliver an integration plan grounded in the actual codebase, with the smallest reasonable implementation scope for a working Push-to-talk Voice-enabled AI Agent.
