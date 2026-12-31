package com.lantanagroup.link.validation.utils;

import com.fasterxml.jackson.core.JsonToken;
import com.fasterxml.jackson.core.ObjectCodec;
import com.fasterxml.jackson.core.io.IOContext;
import com.fasterxml.jackson.dataformat.yaml.YAMLFactory;
import com.fasterxml.jackson.dataformat.yaml.YAMLParser;
import org.yaml.snakeyaml.LoaderOptions;
import org.yaml.snakeyaml.events.ScalarEvent;
import org.yaml.snakeyaml.nodes.Tag;

import java.io.IOException;
import java.io.Reader;
import java.util.regex.Pattern;

/**
 * Reads YAML text with whole numbers that start with a zero as decimal, as YAML 1.2 does: 010 is 10. The library
 * follows YAML 1.1, where 010 is octal, so 8, and 08 is not a number at all. Quoted text is not touched. Applies to
 * parsers made from a String or a Reader.
 */
public class DecimalYamlFactory extends YAMLFactory {

    private static final Pattern LEADING_ZERO = Pattern.compile("[-+]?0[0-9]+");
    private static final Pattern ZEROS = Pattern.compile("^([-+]?)0+(?=[0-9])");

    public DecimalYamlFactory() {
    }

    private DecimalYamlFactory(DecimalYamlFactory source) {
        super(source, null);
    }

    @Override
    public YAMLFactory copy() {
        return new DecimalYamlFactory(this);
    }

    @Override
    protected YAMLParser _createParser(Reader reader, IOContext context) {
        return new DecimalYamlParser(context, _parserFeatures, _yamlParserFeatures, _loaderOptions, _objectCodec,
                reader);
    }

    private static final class DecimalYamlParser extends YAMLParser {

        private DecimalYamlParser(IOContext context, int parserFeatures, int formatFeatures,
                                  LoaderOptions loaderOptions, ObjectCodec codec, Reader reader) {
            super(context, parserFeatures, formatFeatures, loaderOptions, codec, reader);
        }

        @Override
        protected JsonToken _decodeScalar(ScalarEvent scalar) throws IOException {
            boolean mayBeNumber = scalar.isPlain()
                    && (scalar.getTag() == null || scalar.getTag().equals(Tag.INT.getValue()));
            if (!mayBeNumber || !LEADING_ZERO.matcher(scalar.getValue()).matches()) {
                return super._decodeScalar(scalar);
            }
            return super._decodeScalar(new ScalarEvent(scalar.getAnchor(), scalar.getTag(), scalar.getImplicit(),
                    ZEROS.matcher(scalar.getValue()).replaceFirst("$1"), scalar.getStartMark(), scalar.getEndMark(),
                    scalar.getScalarStyle()));
        }
    }
}
