using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using NeuroLearn.Application;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// Schemas are stored once in plain lowercase-typed JSON Schema shape (type/properties/items/required/enum).
/// <see cref="GeminiProvider"/> and <see cref="OpenRouterProvider"/> each translate this into their own wire
/// format at call time, so adding a new schema here never requires touching either provider.
/// </summary>
public sealed class AiJsonSchemaRegistry : IAiJsonSchemaRegistry
{
    private readonly ConcurrentDictionary<string, JsonNode> _schemas = new();

    public AiJsonSchemaRegistry()
    {
        Register("TutorTurn", JsonNode.Parse("""
        {
            "type": "object",
            "properties": {
                "reply": { "type": "string" },
                "citations": {
                    "type": "array",
                    "items": {
                        "type": "object",
                        "properties": {
                            "documentId": { "type": "string" },
                            "chunkId": { "type": "string" },
                            "quote": { "type": "string" }
                        },
                        "required": ["documentId", "chunkId", "quote"]
                    }
                },
                "followUps": { "type": "array", "items": { "type": "string" } }
            },
            "required": ["reply", "citations", "followUps"]
        }
        """)!);

        Register("DocumentIntelligence", JsonNode.Parse("""
        {
            "type": "object",
            "properties": {
                "summary": { "type": "string" },
                "keywords": { "type": "array", "items": { "type": "string" } },
                "concepts": {
                    "type": "array",
                    "items": {
                        "type": "object",
                        "properties": {
                            "name": { "type": "string" },
                            "summary": { "type": "string" }
                        },
                        "required": ["name", "summary"]
                    }
                },
                "prerequisiteSuggestions": { "type": "array", "items": { "type": "string" } }
            },
            "required": ["summary", "keywords", "concepts", "prerequisiteSuggestions"]
        }
        """)!);

        Register("QuizGeneration", JsonNode.Parse("""
        {
            "type": "object",
            "properties": {
                "questions": {
                    "type": "array",
                    "items": {
                        "type": "object",
                        "properties": {
                            "prompt": { "type": "string" },
                            "options": { "type": "array", "items": { "type": "string" } },
                            "correctOption": { "type": "integer" },
                            "explanation": { "type": "string" },
                            "sourceChunkId": { "type": ["string", "null"] },
                            "sourceQuote": { "type": ["string", "null"] }
                        },
                        "required": ["prompt", "options", "correctOption", "explanation", "sourceChunkId", "sourceQuote"]
                    }
                }
            },
            "required": ["questions"]
        }
        """)!);

        Register("FlashcardGeneration", JsonNode.Parse("""
        {
            "type": "object",
            "properties": {
                "cards": {
                    "type": "array",
                    "items": {
                        "type": "object",
                        "properties": {
                            "front": { "type": "string" },
                            "back": { "type": "string" },
                            "sourceReference": { "type": ["string", "null"] }
                        },
                        "required": ["front", "back", "sourceReference"]
                    }
                }
            },
            "required": ["cards"]
        }
        """)!);

        Register("LearningExplanation", JsonNode.Parse("""
        {
            "type": "object",
            "properties": {
                "explanation": { "type": "string" }
            },
            "required": ["explanation"]
        }
        """)!);
    }

    public void Register(string schemaName, JsonNode schema) => _schemas[schemaName] = schema;

    public bool TryGet(string schemaName, out JsonNode? schema) => _schemas.TryGetValue(schemaName, out schema);
}
