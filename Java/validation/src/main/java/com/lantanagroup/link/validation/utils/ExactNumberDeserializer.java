package com.lantanagroup.link.validation.utils;

import com.fasterxml.jackson.core.JsonParser;
import com.fasterxml.jackson.core.JsonToken;
import com.fasterxml.jackson.databind.DeserializationContext;
import com.fasterxml.jackson.databind.JsonDeserializer;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.node.ArrayNode;
import com.fasterxml.jackson.databind.node.NullNode;
import com.fasterxml.jackson.databind.node.ObjectNode;

import java.io.IOException;
import java.math.BigDecimal;

/**
 * Reads JSON or YAML into a tree without rounding its numbers, so a rule on their decimals sees what was sent. By
 * default 0.500000000000000000001 is read as a double, 0.5. A number a double holds exactly as written is still read
 * as one, so the tree is written out the same as before.
 */
public class ExactNumberDeserializer extends JsonDeserializer<JsonNode> {

    @Override
    public JsonNode deserialize(JsonParser parser, DeserializationContext context) throws IOException {
        JsonToken token = parser.currentToken();
        if (token == JsonToken.START_OBJECT) {
            ObjectNode object = context.getNodeFactory().objectNode();
            for (String name = parser.nextFieldName(); name != null; name = parser.nextFieldName()) {
                parser.nextToken();
                object.set(name, deserialize(parser, context));
            }
            return object;
        }
        if (token == JsonToken.START_ARRAY) {
            ArrayNode array = context.getNodeFactory().arrayNode();
            while (parser.nextToken() != JsonToken.END_ARRAY) {
                array.add(deserialize(parser, context));
            }
            return array;
        }
        if (token == JsonToken.VALUE_NUMBER_FLOAT && !parser.isNaN()) {
            BigDecimal exact = parser.getDecimalValue();
            double rounded = exact.doubleValue();
            boolean same = Double.isFinite(rounded) && BigDecimal.valueOf(rounded).compareTo(exact) == 0;
            return same ? context.getNodeFactory().numberNode(rounded) : context.getNodeFactory().numberNode(exact);
        }
        return token == JsonToken.VALUE_NULL ? NullNode.getInstance() : context.readTree(parser);
    }

    // a null given is kept as a JSON null, as for any other JsonNode field
    @Override
    public JsonNode getNullValue(DeserializationContext context) {
        return NullNode.getInstance();
    }
}
